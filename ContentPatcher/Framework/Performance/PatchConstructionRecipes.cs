using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Globalization;
using ContentPatcher.Framework.Conditions;
using ContentPatcher.Framework.Constants;
using ContentPatcher.Framework.Patches;
using ContentPatcher.Framework.TextOperations;
using ContentPatcher.Framework.Tokens;
using ContentPatcher.Framework.Tokens.Json;
using ContentPatcher.Framework.Performance;
using Newtonsoft.Json.Linq;
using Pathoschild.Stardew.Common.Utilities;
using StardewModdingAPI;
using StardewModdingAPI.Events;

namespace ContentPatcher.Framework;

internal partial class PatchLoader
{
    internal sealed class ConstructionSlot
    {
        internal bool CaptureCommon { get; }
        internal bool CaptureBody { get; }
        internal CommonRecipe? Common;
        internal BodyRecipe? Body;
        internal bool Committed;
        internal string? CommonCulture, BodyCulture;
        internal ConstructionSlot(bool common, bool body) { this.CaptureCommon = common; this.CaptureBody = body; }
    }

    internal sealed record CommonFields(IManagedTokenString? Target, IManagedTokenString? Locale, IManagedTokenString? From, InvariantDictionary<IManagedTokenString>? Locals, bool Enabled, UpdateRate Rate);
    internal delegate CommonFields CommonRecipe(LogPathBuilder path);
    internal delegate IPatch BodyRecipe(BuildArgs args);
    internal sealed record BuildArgs(PatchLoader Loader, RawContentPack Pack, TokenParser Parser, IInvariantSet RequiredMods,
        int[] Index, LogPathBuilder Path, Patch? Parent, InvariantDictionary<IManagedTokenString>? Inherited, Condition[] Conditions, CommonFields Common);

    /// <summary>Compile only independent literal descriptors. Never retain native contextual, pack, condition or patch objects.</summary>
    private sealed class UnsupportedRecipeException : Exception { }

    private sealed record LiteralSpec(string? Raw, string Suffix)
    {
        public IManagedTokenString Build(Frame frame)
        {
            if (!frame.Literals.TryGetValue(this, out var value))
            {
                value = new LiteralString(this.Raw, new LogPathBuilder(frame.Path.ToString() + this.Suffix));
                frame.Literals.Add(this, value);
            }
            return value;
        }
    }

    private sealed class Frame(LogPathBuilder path)
    {
        public LogPathBuilder Path { get; } = path;
        public readonly Dictionary<LiteralSpec, IManagedTokenString> Literals = new(ReferenceEqualityComparer.Instance);
    }

    private sealed class CaptureGraph(LogPathBuilder path)
    {
        private readonly string Root = path.ToString();
        private readonly Dictionary<ITokenString, LiteralSpec> Literals = new(ReferenceEqualityComparer.Instance);

        public LiteralSpec? Optional(ITokenString? value) => value == null ? null : this.Literal(value);

        public LiteralSpec Literal(ITokenString value)
        {
            if (this.Literals.TryGetValue(value, out var found))
                return found;
            if (value.GetType() != typeof(LiteralString) || !value.IsReady || value.IsMutable || value.HasAnyTokens)
                throw new UnsupportedRecipeException();
            if (value.Path != this.Root && !value.Path.StartsWith(this.Root + " > ", StringComparison.Ordinal))
                throw new UnsupportedRecipeException();
            var spec = new LiteralSpec(value.Raw, value.Path[this.Root.Length..]);
            this.Literals.Add(value, spec);
            return spec;
        }

        public Func<Frame, TokenRectangle?> Rectangle(TokenRectangle? rect)
        {
            if (rect == null) return _ => null;
            var x = this.Literal(rect.X); var y = this.Literal(rect.Y);
            var w = this.Literal(rect.Width); var h = this.Literal(rect.Height);
            return f => new TokenRectangle(x.Build(f), y.Build(f), w.Build(f), h.Build(f));
        }

        public Func<Frame, TokenPosition> Position(TokenPosition pos)
        {
            var x = this.Literal(pos.X); var y = this.Literal(pos.Y);
            return f => new TokenPosition(x.Build(f), y.Build(f));
        }

        public static Func<TokenizableJToken?> Json(TokenizableJToken? value)
        {
            if (value == null) return () => null;
            if (value.IsMutable || !value.IsReady || value.GetTokenStrings().Any())
                throw new UnsupportedRecipeException();
            JToken template = value.Value.DeepClone();
            return () => new TokenizableJToken(template.DeepClone(), []);
        }

        public Func<Frame, EditDataPatchRecord> Record(EditDataPatchRecord value)
        {
            var key = this.Literal(value.Key); var json = Json(value.Value);
            return f => new EditDataPatchRecord(key.Build(f), json());
        }

        public Func<Frame, EditDataPatchField> Field(EditDataPatchField value)
        {
            var entry = this.Literal(value.EntryKey); var key = this.Literal(value.FieldKey); var json = Json(value.Value);
            return f => new EditDataPatchField(entry.Build(f), key.Build(f), json());
        }

        public Func<Frame, EditDataPatchMoveRecord> Move(EditDataPatchMoveRecord value)
        {
            var id = this.Literal(value.ID); var before = this.Optional(value.BeforeId); var after = this.Optional(value.AfterId);
            var pos = value.ToPosition;
            return f => new EditDataPatchMoveRecord(id.Build(f), before?.Build(f), after?.Build(f), pos);
        }

        public Func<Frame, EditMapPatchProperty> MapProperty(EditMapPatchProperty value)
        {
            var key = this.Literal(value.Key); var val = this.Optional(value.Value);
            return f => new EditMapPatchProperty(key.Build(f), val?.Build(f));
        }

        public Func<Frame, EditMapPatchTile> MapTile(EditMapPatchTile value)
        {
            var position = this.Position(value.Position); var layer = this.Literal(value.Layer!);
            var index = this.Optional(value.SetIndex); var tilesheet = this.Optional(value.SetTilesheet);
            var remove = this.Optional(value.Remove);
            var properties = value.SetProperties.Select(p => (Key: this.Literal(p.Key), Value: this.Optional(p.Value))).ToArray();
            return f => new EditMapPatchTile(position(f), layer.Build(f), index?.Build(f), tilesheet?.Build(f),
                properties.ToDictionary(p => p.Key.Build(f), p => p.Value?.Build(f)), remove?.Build(f));
        }

        public Func<Frame, ITextOperation> Text(ITextOperation value)
        {
            if (value is not BaseTextOperation operation)
                throw new UnsupportedRecipeException();
            var target = operation.Target.Select(this.Literal).ToArray();
            switch (value)
            {
                case AppendOrPrependTextOperation append when value.GetType() == typeof(AppendOrPrependTextOperation):
                    var mode = append.Operation; var text = this.Literal(append.Value); var delimiter = append.Delimiter;
                    return f => new AppendOrPrependTextOperation(mode, target.Select(t => t.Build(f)).ToArray(), text.Build(f), delimiter);
                case RemoveDelimitedTextOperation remove when value.GetType() == typeof(RemoveDelimitedTextOperation):
                    var search = this.Literal(remove.Search); var removeDelimiter = remove.Delimiter; var removeMode = remove.ReplaceMode;
                    return f => new RemoveDelimitedTextOperation(target.Select(t => t.Build(f)).ToArray(), search.Build(f), removeDelimiter, removeMode);
                case ReplaceDelimitedTextOperation replace when value.GetType() == typeof(ReplaceDelimitedTextOperation):
                    var match = this.Literal(replace.Search); var replacement = this.Literal(replace.ReplaceWith);
                    var replaceDelimiter = replace.Delimiter; var replaceMode = replace.ReplaceMode;
                    return f => new ReplaceDelimitedTextOperation(target.Select(t => t.Build(f)).ToArray(), match.Build(f), replacement.Build(f), replaceDelimiter, replaceMode);
                default: throw new UnsupportedRecipeException();
            }
        }
    }

    private static void CaptureCommonFields(ConstructionSlot? slot, LogPathBuilder path, CommonFields values)
    {
        if (slot is not { CaptureCommon: true }) return;
        try { slot.Common = CompileCommon(path, values); slot.CommonCulture = CaptureCulture(); }
        catch (UnsupportedRecipeException) { }
    }

    internal static CommonRecipe CompileCommon(LogPathBuilder path, CommonFields values)
    {
        var graph = new CaptureGraph(path);
        var target = graph.Optional(values.Target); var locale = graph.Optional(values.Locale); var from = graph.Optional(values.From);
        var locals = values.Locals?.Select(p => (p.Key, Value: graph.Literal(p.Value))).ToArray();
        bool enabled = values.Enabled; var rate = values.Rate;
        return nextPath =>
        {
            var frame = new Frame(nextPath);
            InvariantDictionary<IManagedTokenString>? fresh = null;
            if (locals != null)
            {
                fresh = new();
                foreach (var local in locals) fresh.Add(local.Key, local.Value.Build(frame));
            }
            return new CommonFields(target?.Build(frame), locale?.Build(frame), from?.Build(frame), fresh, enabled, rate);
        };
    }

    private static void CaptureBody(ConstructionSlot? slot, Func<BodyRecipe> compile)
    {
        if (slot is not { CaptureBody: true }) return;
        try { slot.Body = compile(); slot.BodyCulture = CaptureCulture(); }
        catch (UnsupportedRecipeException) { }
    }

    private static BodyRecipe CompileInclude() => a => new IncludePatch(a.Index, a.Path, a.Conditions, a.Common.From!, a.Common.Rate,
        a.Inherited, a.Common.Locals, a.Pack, a.Parent, a.Loader.ParseAssetName, a.Loader.Monitor, a.Loader);

    private static BodyRecipe CompileLoad(AssetLoadPriority priority) => a => new LoadPatch(
        indexPath: a.Index, path: a.Path, assetName: a.Common.Target!, assetLocale: a.Common.Locale, priority: priority,
        updateRate: a.Common.Rate, inheritedLocalTokens: a.Inherited, localTokens: a.Common.Locals, conditions: a.Conditions,
        localAsset: a.Common.From!, contentPack: a.Pack.ContentPack, migrator: a.Pack.Migrator, parentPatch: a.Parent, parseAssetName: a.Loader.ParseAssetName);

    private static BodyRecipe CompileImage(LogPathBuilder path, AssetEditPriority priority, PatchImageMode mode, TokenRectangle? from, TokenRectangle? to)
    {
        var graph = new CaptureGraph(path); var source = graph.Rectangle(from); var target = graph.Rectangle(to);
        return a =>
        {
            var frame = new Frame(a.Path);
            return new EditImagePatch(indexPath: a.Index, path: a.Path, assetName: a.Common.Target!, assetLocale: a.Common.Locale,
                priority: priority, conditions: a.Conditions, inheritedLocalTokens: a.Inherited, localTokens: a.Common.Locals,
                fromAsset: a.Common.From!, fromArea: source(frame), toArea: target(frame), patchMode: mode, updateRate: a.Common.Rate,
                contentPack: a.Pack.ContentPack, migrator: a.Pack.Migrator, parentPatch: a.Parent, monitor: a.Loader.Monitor, parseAssetName: a.Loader.ParseAssetName);
        };
    }

    private static BodyRecipe CompileData(LogPathBuilder path, AssetEditPriority priority, IEnumerable<EditDataPatchRecord>? records,
        IEnumerable<EditDataPatchField>? fields, IEnumerable<EditDataPatchMoveRecord>? moves, IEnumerable<IManagedTokenString>? targetField, IEnumerable<ITextOperation> textOperations)
    {
        var graph = new CaptureGraph(path);
        var rs = records?.Select(graph.Record).ToArray(); var fs = fields?.Select(graph.Field).ToArray();
        var ms = moves?.Select(graph.Move).ToArray(); var ts = targetField?.Select(graph.Literal).ToArray();
        var ops = textOperations.Select(graph.Text).ToArray();
        return a =>
        {
            var frame = new Frame(a.Path);
            return new EditDataPatch(indexPath: a.Index, path: a.Path, assetName: a.Common.Target!, assetLocale: a.Common.Locale,
                priority: priority, conditions: a.Conditions, fromFile: a.Common.From, records: rs?.Select(r => r(frame)).ToArray(),
                fields: fs?.Select(r => r(frame)).ToArray(), moveRecords: ms?.Select(r => r(frame)).ToArray(),
                textOperations: ops.Select(r => r(frame)).ToArray(), targetField: ts?.Select(r => r.Build(frame)).ToArray(), updateRate: a.Common.Rate,
                inheritedLocalTokens: a.Inherited, localTokens: a.Common.Locals, contentPack: a.Pack.ContentPack, migrator: a.Pack.Migrator,
                parentPatch: a.Parent, monitor: a.Loader.Monitor, parseAssetName: a.Loader.ParseAssetName, tryParseFields: a.Loader.BindDataParser(a));
        };
    }

    private EditDataPatch.TryParseFieldsDelegate BindDataParser(BuildArgs a)
    {
        // Keep the native per-live-patch parser for legacy data reloads. No parser is in the cached recipe.
        var parser = a.Parser; var required = a.RequiredMods; var path = a.Path;
        bool Parse(IContext context, ConfigModels.PatchConfig raw, out List<EditDataPatchRecord> records, out List<EditDataPatchField> fields,
            out List<EditDataPatchMoveRecord> moves, out List<IManagedTokenString> target, [NotNullWhen(false)] out string? error)
            => this.TryParseEditDataFields(raw, parser, required, path, out records, out fields, out moves, out target, out error);
        return Parse;
    }

    private static BodyRecipe CompileMap(LogPathBuilder path, AssetEditPriority priority, PatchMapMode mode, TokenRectangle? from, TokenRectangle? to,
        IEnumerable<EditMapPatchProperty> properties, IEnumerable<EditMapPatchTile> tiles, IEnumerable<IManagedTokenString> npcWarps,
        IEnumerable<IManagedTokenString> warps, IEnumerable<ITextOperation> textOperations)
    {
        var graph = new CaptureGraph(path);
        var source = graph.Rectangle(from); var target = graph.Rectangle(to);
        var ps = properties.Select(graph.MapProperty).ToArray(); var ts = tiles.Select(graph.MapTile).ToArray();
        var ns = npcWarps.Select(graph.Literal).ToArray(); var ws = warps.Select(graph.Literal).ToArray(); var ops = textOperations.Select(graph.Text).ToArray();
        return a =>
        {
            var frame = new Frame(a.Path);
            return new EditMapPatch(indexPath: a.Index, path: a.Path, assetName: a.Common.Target!, assetLocale: a.Common.Locale,
                priority: priority, conditions: a.Conditions, fromAsset: a.Common.From, fromArea: source(frame), toArea: target(frame),
                patchMode: mode, mapProperties: ps.Select(p => p(frame)).ToArray(), mapTiles: ts.Select(p => p(frame)).ToArray(),
                addNpcWarps: ns.Select(p => p.Build(frame)).ToArray(), addWarps: ws.Select(p => p.Build(frame)).ToArray(),
                textOperations: ops.Select(p => p(frame)).ToArray(), updateRate: a.Common.Rate, inheritedLocalTokens: a.Inherited,
                localTokens: a.Common.Locals, contentPack: a.Pack.ContentPack, migrator: a.Pack.Migrator,
                parentPatch: a.Parent, monitor: a.Loader.Monitor, parseAssetName: a.Loader.ParseAssetName);
        };
    }

    private static string CaptureCulture()
    {
        var c = CultureInfo.CurrentCulture;
        return c.Name + "\\0" + c.NumberFormat.PositiveSign + "\\0" + c.NumberFormat.NegativeSign;
    }

    private static bool TryReplayCommon(ConstructionSlot? slot, LogPathBuilder path, [NotNullWhen(true)] out CommonFields? values)
    {
        values = null;
        if (slot?.Common == null || slot.CommonCulture != CaptureCulture()) return false;
        try { values = slot.Common(path); return true; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            IncludeConstructionCache.Reset();
            return false;
        }
    }

    private static bool TryReplayBody(ConstructionSlot? slot, BuildArgs args, [NotNullWhen(true)] out IPatch? patch)
    {
        patch = null;
        if (slot?.Body == null || slot.BodyCulture != CaptureCulture()) return false;
        try { patch = slot.Body(args); return true; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            IncludeConstructionCache.Reset();
            return false;
        }
    }
}
