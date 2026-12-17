using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wraithcairn;

/// <summary>
/// session.json: which workspace files are open as tabs, in which window,
/// in what order, and which one is active. The workspace files themselves
/// (workspace.json, layouts/NAME.json, or any .json the user picked) hold
/// the layouts and panes; this file only points at them.
///
/// Paths inside the config folder are stored relative to it, so a copied
/// config folder keeps working. Writes are atomic (temp file + rename).
///
/// Launching with --workspace NAME runs an ephemeral session bound to that
/// one workspace file: it never reads or writes session.json, so a named
/// instance can run next to the default one.
/// </summary>
public sealed class SessionFile
{
    public int Version { get; set; } = 1;

    /// <summary>Index of the window that was focused last.</summary>
    public int SelectedWindow { get; set; }

    public List<SessionWindow> Windows { get; set; } = [];

    public static string SessionPath => Path.Combine(AppConfig.ConfigDir, "session.json");

    /// <summary>True when this process does not persist session.json (--workspace NAME).</summary>
    public static bool Ephemeral => NamedLayouts.ActiveName is not null;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// The session to start with. --workspace NAME: one window on that file.
    /// No session.json yet (first run after upgrading): one window on
    /// workspace.json, which is exactly what used to be restored.
    /// </summary>
    public static SessionFile LoadOrDefault()
    {
        if (!Ephemeral && File.Exists(SessionPath))
        {
            try
            {
                SessionFile? loaded = JsonSerializer.Deserialize<SessionFile>(File.ReadAllText(SessionPath), JsonOptions);
                if (loaded is not null)
                {
                    loaded.Windows.RemoveAll(w => w is null);
                    foreach (SessionWindow window in loaded.Windows)
                    {
                        window.Workspaces.RemoveAll(ws => ws is null || string.IsNullOrWhiteSpace(ws.Path));
                    }

                    if (loaded.Windows.Count > 0)
                    {
                        return loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"session load failed: {ex.Message}");
            }
        }

        return Single(NamedLayouts.ActivePath);
    }

    /// <summary>A session of one window showing one workspace file.</summary>
    public static SessionFile Single(string workspacePath) => new()
    {
        Windows = [new SessionWindow { Workspaces = [new SessionWorkspace { Path = ToStored(workspacePath) }] }],
    };

    public void Save()
    {
        if (Ephemeral)
        {
            return;
        }

        Directory.CreateDirectory(AppConfig.ConfigDir);
        string tmp = SessionPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(tmp, SessionPath, overwrite: true);
    }

    /// <summary>Absolute path for a stored (possibly config-relative or ~) path.</summary>
    public static string Resolve(string stored)
    {
        string expanded = stored.StartsWith('~')
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + stored[1..]
            : stored;
        return Path.GetFullPath(Path.IsPathRooted(expanded)
            ? expanded
            : Path.Combine(AppConfig.ConfigDir, expanded));
    }

    /// <summary>Config-relative when inside the config folder, absolute otherwise.</summary>
    public static string ToStored(string path)
    {
        string full = Path.GetFullPath(path);
        string config = Path.GetFullPath(AppConfig.ConfigDir);
        string relative = Path.GetRelativePath(config, full);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? full
            : relative.Replace('\\', '/');
    }

    /// <summary>Tab label for a workspace file: its name, "default" for workspace.json.</summary>
    public static string DefaultLabel(string path)
    {
        string full = Path.GetFullPath(path);
        if (string.Equals(full, Path.GetFullPath(NamedLayouts.PathFor(null)), PathComparison))
        {
            return "default";
        }

        return Path.GetFileNameWithoutExtension(full);
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), PathComparison);

    private static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
}

/// <summary>One window: its workspace tabs in order, and its size.</summary>
public sealed class SessionWindow
{
    public List<SessionWorkspace> Workspaces { get; set; } = [];

    /// <summary>Index into <see cref="Workspaces"/> of the tab shown.</summary>
    public int ActiveWorkspace { get; set; }

    /// <summary>Window size; null = take it from the workspace file (first run, --workspace).</summary>
    public int? Width { get; set; }

    public int? Height { get; set; }

    public bool Maximized { get; set; }
}

/// <summary>One workspace tab: the file, and an optional label overriding its name.</summary>
public sealed class SessionWorkspace
{
    public string Path { get; set; } = string.Empty;

    public string? Label { get; set; }
}
