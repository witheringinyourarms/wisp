using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wisp.Data;

namespace Wisp.Services;

public static class AppPaths
{
    /// <summary>%APPDATA%\Wisp — settings and user presets.</summary>
    public static string DataDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Wisp");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string PresetsFile => Path.Combine(DataDir, "presets.json");
    public static string LogFile => Path.Combine(DataDir, "wisp.log");
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>Writes atomically (temp file + replace) so a crash never leaves a half-written file.</summary>
    public static void WriteAtomic<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        if (File.Exists(path)) File.Replace(tmp, path, null, true);
        else File.Move(tmp, path);
    }

    public static T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
    }
}

public static class Log
{
    private static readonly object Gate = new();
    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                var fi = new FileInfo(AppPaths.LogFile);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                File.AppendAllText(AppPaths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
        }
        catch { /* logging must never take the app down */ }
    }
}

/// <summary>Loads and saves <see cref="AppSettings"/>; saves are debounced to avoid disk churn while dragging sliders.</summary>
public sealed class SettingsService
{
    private readonly System.Windows.Threading.DispatcherTimer _saveTimer;
    public AppSettings Settings { get; private set; }
    public bool LoadedFromDisk { get; }

    public SettingsService()
    {
        AppSettings? loaded = null;
        try { loaded = Json.Read<AppSettings>(AppPaths.SettingsFile); }
        catch (Exception ex)
        {
            Log.Write("Settings were unreadable and have been reset: " + ex.Message);
            try { File.Copy(AppPaths.SettingsFile, AppPaths.SettingsFile + ".bad", true); } catch { }
        }
        LoadedFromDisk = loaded != null;
        Settings = loaded ?? new AppSettings();
        Settings.Engine ??= new();
        Settings.Engine.Interactions ??= new();
        Settings.Hotkey ??= new();
        _saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
    }

    public void Save() { _saveTimer.Stop(); _saveTimer.Start(); }

    public void SaveNow()
    {
        _saveTimer.Stop();
        try { Json.WriteAtomic(AppPaths.SettingsFile, Settings); }
        catch (Exception ex) { Log.Write("Could not save settings: " + ex.Message); }
    }

    public void Reset()
    {
        var keepFavorites = Settings.FavoritePresetIds;
        Settings = new AppSettings { FavoritePresetIds = keepFavorites };
        SaveNow();
    }
}

/// <summary>User presets on disk plus the built-in library.</summary>
public sealed class PresetStore
{
    private readonly List<Preset> _user = new();
    public IReadOnlyList<Preset> User => _user;
    public IEnumerable<Preset> All => _user.Concat(PresetLibrary.BuiltIns);
    public event Action? Changed;

    private sealed class PresetFile { public int Version { get; set; } = 1; public List<Preset> Presets { get; set; } = new(); }

    public PresetStore()
    {
        try
        {
            var file = Json.Read<PresetFile>(AppPaths.PresetsFile);
            if (file != null) _user.AddRange(file.Presets.Where(Valid));
        }
        catch (Exception ex)
        {
            Log.Write("User presets were unreadable: " + ex.Message);
            try { File.Copy(AppPaths.PresetsFile, AppPaths.PresetsFile + ".bad", true); } catch { }
        }
    }

    private static bool Valid(Preset p) => p.Composition?.Layers != null && p.Composition.Layers.Count > 0 && !string.IsNullOrWhiteSpace(p.Name);

    public Preset? Find(Guid? id) => id == null ? null : All.FirstOrDefault(p => p.Id == id);

    private void Persist()
    {
        try { Json.WriteAtomic(AppPaths.PresetsFile, new PresetFile { Presets = _user }); }
        catch (Exception ex) { Log.Write("Could not save presets: " + ex.Message); }
        Changed?.Invoke();
    }

    public string UniqueName(string baseName)
    {
        var names = All.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(baseName)) return baseName;
        for (int i = 2; ; i++) { var n = $"{baseName} {i}"; if (!names.Contains(n)) return n; }
    }

    public Preset Add(string name, Wisp.Engine.Model.CompositionConfig composition, string description = "")
    {
        var p = new Preset { Name = UniqueName(name.Trim()), Description = description, Composition = composition.Clone() };
        foreach (var l in p.Composition.Layers) l.Id = Guid.NewGuid();
        _user.Insert(0, p);
        Persist();
        return p;
    }

    public Preset Duplicate(Preset source)
    {
        var p = source.Clone(newIdentity: true);
        p.Name = UniqueName(source.Name + " copy");
        _user.Insert(0, p);
        Persist();
        return p;
    }

    public void Update(Preset preset, Wisp.Engine.Model.CompositionConfig composition)
    {
        if (preset.IsBuiltIn) throw new InvalidOperationException("Built-in presets are read-only.");
        preset.Composition = composition.Clone();
        Persist();
    }

    public void Rename(Preset preset, string name)
    {
        if (preset.IsBuiltIn || string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (!string.Equals(name, preset.Name, StringComparison.OrdinalIgnoreCase)) name = UniqueName(name);
        preset.Name = name;
        Persist();
    }

    public void Delete(Preset preset)
    {
        if (preset.IsBuiltIn) return;
        _user.Remove(preset);
        Persist();
    }

    public void DeleteAllUser()
    {
        _user.Clear();
        Persist();
    }

    /// <summary>Exports presets as a .wisp file (JSON).</summary>
    public static void Export(string path, IEnumerable<Preset> presets) =>
        Json.WriteAtomic(path, new PresetFile { Presets = presets.Select(p => { var c = p.Clone(newIdentity: false); return c; }).ToList() });

    /// <summary>Imports presets from a .wisp/.json file; returns how many were added.</summary>
    public int Import(string path)
    {
        var text = File.ReadAllText(path);
        List<Preset>? presets = null;
        try { presets = System.Text.Json.JsonSerializer.Deserialize<PresetFile>(text, Json.Options)?.Presets; } catch { }
        if (presets == null || presets.Count == 0)
        {
            var single = System.Text.Json.JsonSerializer.Deserialize<Preset>(text, Json.Options);
            presets = single != null ? new List<Preset> { single } : new();
        }
        int added = 0;
        foreach (var p in presets.Where(Valid))
        {
            // clamp to the engine's layer limit and drop unknown families defensively
            p.Composition.Layers = p.Composition.Layers.Where(l => Enum.IsDefined(l.Family)).Take(Wisp.Engine.EffectScene.MaxLayers).ToList();
            if (p.Composition.Layers.Count == 0) continue;
            var copy = p.Clone(newIdentity: true);
            copy.Name = UniqueName(p.Name);
            _user.Insert(0, copy);
            added++;
        }
        if (added > 0) Persist();
        return added;
    }
}
