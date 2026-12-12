using System.Text.Json.Serialization;
using Wisp.Engine.Model;

namespace Wisp.Data;

/// <summary>A named composition the user can apply. Built-in presets ship with the app and are read-only.</summary>
public sealed class Preset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Untitled";
    public string Description { get; set; } = "";
    public CompositionConfig Composition { get; set; } = new();
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    [JsonIgnore] public bool IsBuiltIn { get; set; }
    /// <summary>The family whose signature look this preset is (shown on Explore cards).</summary>
    [JsonIgnore] public EffectFamily? SignatureOf { get; set; }

    public Preset Clone(bool newIdentity)
    {
        var p = new Preset
        {
            Id = newIdentity ? Guid.NewGuid() : Id,
            Name = Name, Description = Description,
            Composition = Composition.Clone(),
            CreatedUtc = newIdentity ? DateTime.UtcNow : CreatedUtc,
            IsBuiltIn = !newIdentity && IsBuiltIn,
            SignatureOf = newIdentity ? null : SignatureOf,
        };
        if (newIdentity) foreach (var l in p.Composition.Layers) l.Id = Guid.NewGuid();
        return p;
    }

    /// <summary>Distinct family names in layer order, e.g. "Neon + Electricity".</summary>
    public string FamilySummary => string.Join(" + ", Composition.Layers.Select(l => EffectCatalog.Get(l.Family).Name).Distinct());
}

/// <summary>Global hotkey definition (Win32 modifier flags + virtual key).</summary>
public sealed class HotkeySetting
{
    public const uint ModAlt = 1, ModControl = 2, ModShift = 4, ModWin = 8;
    public uint Modifiers { get; set; } = ModControl | ModAlt;
    public uint Key { get; set; } = 0x57; // W
    public bool Enabled { get; set; } = true;

    public override string ToString()
    {
        var parts = new List<string>();
        if ((Modifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((Modifiers & ModAlt) != 0) parts.Add("Alt");
        if ((Modifiers & ModShift) != 0) parts.Add("Shift");
        if ((Modifiers & ModWin) != 0) parts.Add("Win");
        var key = System.Windows.Input.KeyInterop.KeyFromVirtualKey((int)Key);
        parts.Add(key switch
        {
            >= System.Windows.Input.Key.D0 and <= System.Windows.Input.Key.D9 => ((int)(key - System.Windows.Input.Key.D0)).ToString(),
            System.Windows.Input.Key.Oem3 => "`",
            _ => key.ToString(),
        });
        return string.Join(" + ", parts);
    }

    public HotkeySetting Clone() => (HotkeySetting)MemberwiseClone();
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PreviewSurface { Dark, Light }

/// <summary>Everything persisted between sessions (except user presets, which have their own file).</summary>
public sealed class AppSettings
{
    public int Version { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public Guid? ActivePresetId { get; set; }
    /// <summary>The composition actually running (may contain unsaved edits).</summary>
    public CompositionConfig? ActiveComposition { get; set; }
    public bool HasUnsavedChanges { get; set; }
    public List<Guid> RecentPresetIds { get; set; } = new();
    public List<Guid> FavoritePresetIds { get; set; } = new();
    public bool LaunchAtStartup { get; set; }
    public bool StartMinimized { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool ShowTrayHint { get; set; } = true;
    public HotkeySetting Hotkey { get; set; } = new();
    public EngineOptions Engine { get; set; } = new();
    public PreviewSurface PreviewBackground { get; set; } = PreviewSurface.Dark;
    public double WindowWidth { get; set; } = 1320;
    public double WindowHeight { get; set; } = 860;
}
