using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;
using Pathoschild.Stardew.Common;

namespace ContentPatcher.Framework.ConfigModels;

/// <summary>The mod configuration.</summary>
internal class ModConfig
{
    /*********
    ** Accessors
    *********/
    /// <summary>Whether to enable debug features.</summary>
    public bool EnableDebugFeatures { get; set; }

    /// <summary>Replay qualified native Include construction plans. Disable to compare against the native loader.</summary>
    public bool EnableCompiledIncludeConstruction { get; set; } = true;

    /// <summary>Enable bounded native context graph compilation and value memoization.</summary>
    public bool EnableCompiledContextEvaluation { get; set; } = true;

    /// <summary>Enable bounded native asset candidate plans and compiled dispatch.</summary>
    public bool EnableCompiledAssetDispatch { get; set; } = true;

    /// <summary>Enable native data metadata, map tile lookup and CPU image region optimizations.</summary>
    public bool EnableOptimizedPatchBodies { get; set; } = true;

    /// <summary>Opt in to reusing byte-verified CPU-only PNG source images. Disable if another mod intercepts raw image loads.</summary>
    public bool EnableExperimentalCpuImageCache { get; set; }

    /// <summary>Advertise native ownership to qualified external optimizers (restart required).</summary>
    public bool EnableNativeHookOwnership { get; set; } = true;

    /// <summary>The key bindings.</summary>
    public ModConfigKeys Controls { get; set; } = new();


    /*********
    ** Public methods
    *********/
    /// <summary>Normalize the model after it's deserialized.</summary>
    /// <param name="context">The deserialization context.</param>
    [OnDeserialized]
    [SuppressMessage("ReSharper", "NullCoalescingConditionIsAlwaysNotNullAccordingToAPIContract", Justification = SuppressReasons.MethodValidatesNullability)]
    [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = SuppressReasons.UsedViaOnDeserialized)]
    public void OnDeserialized(StreamingContext context)
    {
        this.Controls ??= new ModConfigKeys();
    }
}
