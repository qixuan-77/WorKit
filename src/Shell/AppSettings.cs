using System.Text.Json;

namespace WorKit;

internal enum PanelPosition { Right, Left, Top, Bottom, Center }

internal sealed record AppSettings(Hotkey Capture, Hotkey History, bool Recording,
    int MaxCount, int MaxMiB, PanelPosition Position, bool AiPin = true)
{
    public static AppSettings Default => new(Hotkey.Default, Hotkey.History, true, 200, 256, PanelPosition.Right);
    public long MaxBytes => (long)MaxMiB << 20;
    public bool ValidLimits => MaxCount is >= 1 and <= 5000 && MaxMiB is >= 1 and <= 8192 && Enum.IsDefined(Position);

    public Dictionary<int, Hotkey> Bindings(Func<int, bool> bound)
    {
        var bindings = new Dictionary<int, Hotkey> { [Hotkey.Screenshot] = Capture, [Hotkey.Panel] = History };
        for (int digit = 0; digit <= 9; digit++)
            if (bound(digit)) bindings.Add(digit, Hotkey.Digit(digit));
        return bindings;
    }
}

// Only preferences live here. No clipboard text, image data or even slot summaries.
internal sealed class SettingsFile(string? directory, string appDirectory)
{
    private sealed record Document(int Version, string Capture, string History, bool Recording,
        int MaxCount, int MaxMiB, string Position, bool AiPin = true);

    private readonly string? _path = directory == null ? null : Path.Combine(directory, "WorKit.settings.json");
    private bool _protected;
    public bool Protected => _protected;

    public AppSettings Read(out string? warning)
    {
        warning = null;
        var defaults = AppSettings.Default;
        try
        {
            if (File.Exists(_path))
            {
                if (new FileInfo(_path).Length > 8192) throw new InvalidDataException();
                var doc = JsonSerializer.Deserialize<Document>(File.ReadAllText(_path));
                if (doc is not { Version: 1, Capture: not null, History: not null } ||
                    !Hotkey.TryParse(doc.Capture, out var capture) || !Hotkey.TryParse(doc.History, out var history) ||
                    !Enum.TryParse<PanelPosition>(doc.Position, out var position))
                    throw new InvalidDataException();
                var settings = new AppSettings(capture, history, doc.Recording, doc.MaxCount, doc.MaxMiB, position, doc.AiPin);
                if (!settings.ValidLimits) throw new InvalidDataException();
                return settings;
            }

            string legacy = Path.Combine(appDirectory, "WorKit.hotkey");
            if (!File.Exists(legacy)) return defaults;
            if (new FileInfo(legacy).Length >= 128 ||
                !Hotkey.TryParse(File.ReadAllText(legacy), out var old))
            {
                warning = "旧快捷键配置无效，已使用默认组合。";
                return defaults;
            }
            if (old.KeysData != (Keys.Control | Keys.Alt | Keys.A)) defaults = defaults with { Capture = old };
            // Keep the old file untouched, including when migration fails.
            try { Write(defaults); }
            catch (Exception) { warning = "旧快捷键已加载，但未能保存至本地设置目录。"; }
            return defaults;
        }
        catch (Exception)
        {
            _protected = true;
            warning = "设置损坏、不可读取或来自更新版本。已暂停记录，请备份并检查设置文件。";
            return defaults with { Recording = false };
        }
    }

    public void Write(AppSettings settings)
    {
        if (_protected || !settings.ValidLimits || _path == null || directory == null) throw new InvalidDataException();
        Directory.CreateDirectory(directory);
        var value = new Document(1, settings.Capture.ToString(), settings.History.ToString(),
            settings.Recording, settings.MaxCount, settings.MaxMiB, settings.Position.ToString(), settings.AiPin);
        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, value);
                file.Flush(true);
            }
            File.Move(temp, _path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
