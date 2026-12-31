using System;
using System.Collections.Generic;
using System.Linq;
using ContentPatcher.Framework.Lexing.LexTokens;

namespace ContentPatcher.Framework.Performance;

/// <summary>Cache pre-migration lexical trees, never expose shared mutable token or argument objects.</summary>
internal static class LexicalTemplateCache
{
    private readonly record struct Key(string Raw, bool ImpliedBraces, bool Trim);
    private static readonly AdaptiveCache<Key, ILexToken[]> Cache = new(8L * 1024 * 1024, 256, 4096);

    public static IEnumerable<ILexToken> Parse(string? raw, bool impliedBraces, bool trim, Func<IEnumerable<ILexToken>> parse)
    {
        // Keep the original lazy parse behavior, including failures at enumeration time.
        if (string.IsNullOrEmpty(raw) || raw.Length > 4096 || (!impliedBraces && !raw.Contains("{{")))
        {
            foreach (ILexToken token in parse())
                yield return token;
            yield break;
        }

        var key = new Key(raw, impliedBraces, trim);
        if (Cache.TryGet(key, out ILexToken[] template))
        {
            foreach (ILexToken token in Clone(template))
                yield return token;
            yield break;
        }

        // Preserve incremental enumeration and publish only after complete successful parsing.
        var captured = new List<ILexToken>();
        long weight = 128 + 2L * raw.Length;
        bool cacheable = true;
        foreach (ILexToken token in parse())
        {
            if (cacheable)
            {
                long tokenWeight = Measure(token, 0);
                if (tokenWeight < 0 || weight + tokenWeight > 128 * 1024 || captured.Count >= 256)
                    cacheable = false;
                else
                {
                    captured.Add(CloneToken(token));
                    weight += tokenWeight;
                }
            }
            yield return token;
        }
        if (cacheable)
            Cache.Put(key, captured.ToArray(), weight);
    }

    private static ILexToken[] Clone(ILexToken[] tokens) => tokens.Select(CloneToken).ToArray();

    private static ILexToken CloneToken(ILexToken token) => token switch
    {
        LexTokenLiteral literal => new LexTokenLiteral(literal.Text),
        LexTokenToken named => new LexTokenToken(named.Name, named.InputArgs == null ? null : new LexTokenInput(Clone(named.InputArgs.Parts)), named.ImpliedBraces),
        LexTokenInput input => new LexTokenInput(Clone(input.Parts)),
        _ => throw new InvalidOperationException("Unsupported lexical template")
    };

    private static long Measure(ILexToken token, int depth)
    {
        if (depth > 32)
            return -1;
        switch (token)
        {
            case LexTokenLiteral literal when token.GetType() == typeof(LexTokenLiteral):
                return 80 + 2L * literal.Text.Length;
            case LexTokenToken named when token.GetType() == typeof(LexTokenToken):
                long nested = named.InputArgs == null ? 0 : Measure(named.InputArgs, depth + 1);
                return nested < 0 ? -1 : 112 + 2L * named.Name.Length + nested;
            case LexTokenInput input when token.GetType() == typeof(LexTokenInput):
                long weight = 80;
                foreach (ILexToken part in input.Parts)
                {
                    long child = Measure(part, depth + 1);
                    if (child < 0 || (weight += child) > 128 * 1024)
                        return -1;
                }
                return weight;
            default:
                return -1;
        }
    }

    public static string Stats() => Cache.Snapshot().ToString();
}
