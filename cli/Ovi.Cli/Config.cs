using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ovi.Cli;

/// <summary>What <c>ovi login</c> saves.</summary>
public sealed record StoredConfig(
    [property: JsonPropertyName("server")] string? Server,
    [property: JsonPropertyName("apiKey")] string? ApiKey);

/// <summary>The config file: where it lives, how it is read and how it is written (owner-only on Unix).</summary>
public static class Config
{
    public const string DefaultServer = "https://getovi.link";

    public static string DefaultPath(Func<string, string?> getEnv)
    {
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ovi", "config.json");
        var root = getEnv("XDG_CONFIG_HOME") is { Length: > 0 } xdg
            ? xdg
            : Path.Combine(getEnv("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(root, "ovi", "config.json");
    }

    /// <summary>The saved settings, or none when there is no file. Warns on stderr if other users can read the file.</summary>
    public static StoredConfig? Load(CliContext ctx)
    {
        if (!File.Exists(ctx.ConfigPath)) return null;
        if (!OperatingSystem.IsWindows())
        {
            var shared = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                         UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(ctx.ConfigPath) & shared) != 0)
                ctx.Err.WriteLine($"ovi: warning: {ctx.ConfigPath} holds your API key and other users can read it. Run: chmod 600 \"{ctx.ConfigPath}\"");
        }
        try
        {
            return JsonSerializer.Deserialize<StoredConfig>(File.ReadAllText(ctx.ConfigPath)) ?? new StoredConfig(null, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new CliFailure($"Couldn't read {ctx.ConfigPath}: {ex.Message} Fix or delete it, then run `ovi login`.", ExitCode.Unreachable);
        }
    }

    /// <summary>Writes the file to a temporary name with owner-only permissions, then moves it into place.</summary>
    public static void Save(CliContext ctx, StoredConfig config)
    {
        var path = ctx.ConfigPath;
        var directory = Path.GetDirectoryName(path)!;
        try
        {
            if (!Directory.Exists(directory))
            {
                if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
                else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            var temp = path + ".tmp";
            File.Delete(temp);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options))
                JsonSerializer.Serialize(stream, config, new JsonSerializerOptions { WriteIndented = true });
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CliFailure($"Couldn't save {path}: {ex.Message}", ExitCode.Unreachable);
        }
    }
}
