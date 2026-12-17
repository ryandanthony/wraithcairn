using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wraithcairn;

/// <summary>
/// Program Resume Protocol (OSC 7577): a program tells the terminal how to
/// bring it back after a restart. This file is the terminal side's protocol
/// logic, independent of the UI:
///
///   - a fresh random token per pane session (OSC7577_TOKEN),
///   - verifying a report: mac (SHA-256 of body + ":" + token), time window,
///     then a strict parse; ignored vs rejected exactly as the spec says,
///   - validating the owning pid (alive, same user, inside this pane),
///   - the records, saved per workspace in a 0600 file.
///
/// Spec: https://www.superlogical.com/rex/docs/build/program-resume
/// </summary>
public static class ProgramResume
{
    public const string TokenVariable = "OSC7577_TOKEN";

    /// <summary>How far a report's time may be from our clock, in seconds.</summary>
    public const long TimeWindowSeconds = 60;

    /// <summary>Most argv elements we keep (the spec's minimum is 64).</summary>
    public const int MaxArgs = 256;

    /// <summary>Longest body we verify (the spec's minimum total is 2048 bytes).</summary>
    public const int MaxBodyBytes = 8192;

    /// <summary>Keys this terminal implements (for "need").</summary>
    private static readonly HashSet<string> KnownKeys = new(StringComparer.Ordinal)
    {
        "pid", "time", "argv", "cwd", "clear", "need", "mac",
    };

    /// <summary>A new token: 43 chars of [A-Za-z0-9_-] from 32 random bytes.</summary>
    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public enum Outcome
    {
        /// <summary>No effect at all (bad mac/time, not ours, not whole).</summary>
        Ignored,

        /// <summary>Verified but not accepted: the owner's records are removed.</summary>
        Rejected,

        /// <summary>A record to store (argv) or to remove (clear).</summary>
        Accepted,
    }

    /// <summary>A verified, parsed report.</summary>
    public sealed record Report(int Pid, long Time, IReadOnlyList<string>? Argv, string? Cwd, bool Clear);

    public sealed record Result(Outcome Outcome, Report? Report, int? OwnerPid, string Reason)
    {
        public static Result Ignore(string reason) => new(Outcome.Ignored, null, null, reason);
    }

    /// <summary>
    /// Verifies and parses one OSC 7577 body (the part after "7577;").
    /// <paramref name="lastTime"/> returns the time of the last accepted
    /// report for a pid, if any (older reports are ignored).
    /// </summary>
    public static Result Parse(string body, string token, long now, Func<int, long?>? lastTime = null)
    {
        if (string.IsNullOrEmpty(token) || body.Length == 0 || body == "?" || Encoding.UTF8.GetByteCount(body) > MaxBodyBytes)
        {
            return Result.Ignore("empty, reserved or too long");
        }

        // The mac first: it must be the last key and match, before anything else.
        int macAt = body.LastIndexOf(":mac=", StringComparison.Ordinal);
        if (macAt < 0)
        {
            return Result.Ignore("no mac");
        }

        string mac = body[(macAt + 5)..];
        string signed = body[..macAt];
        if (mac.Length != 64 || !mac.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
        {
            return Result.Ignore("mac is not the last key, or not 64 lowercase hex");
        }

        byte[] expected = SHA256.HashData(Encoding.UTF8.GetBytes(signed + ":" + token));
        byte[] given = Convert.FromHexString(mac);
        if (!CryptographicOperations.FixedTimeEquals(expected, given))
        {
            return Result.Ignore("mac does not match");
        }

        // Then the time (still before the strict parse).
        List<(string Key, string Value)>? pairs = SplitPairs(signed);
        string? timeText = pairs?.LastOrDefault(p => p.Key == "time").Value
            ?? FindLoose(signed, "time");
        if (timeText is null || !IsPositiveInteger(timeText)
            || !long.TryParse(timeText, NumberStyles.None, CultureInfo.InvariantCulture, out long time))
        {
            return Result.Ignore("no usable time");
        }

        if (Math.Abs(now - time) > TimeWindowSeconds)
        {
            return Result.Ignore("time is outside the window");
        }

        // Owner, for a rejection (no usable pid: nothing to remove).
        string? pidText = pairs?.LastOrDefault(p => p.Key == "pid").Value ?? FindLoose(signed, "pid");
        int? owner = pidText is not null && IsPositiveInteger(pidText)
            && int.TryParse(pidText, NumberStyles.None, CultureInfo.InvariantCulture, out int ownerPid)
                ? ownerPid
                : null;

        if (owner is int o && lastTime?.Invoke(o) is long previous && time < previous)
        {
            return Result.Ignore("older than the last accepted report for this pid");
        }

        Result Reject(string reason) => new(Outcome.Rejected, null, owner, reason);

        // Strict parse.
        if (pairs is null)
        {
            return Reject("malformed pair");
        }

        Dictionary<string, string> keys = new(StringComparer.Ordinal);
        foreach ((string key, string value) in pairs)
        {
            if (!keys.TryAdd(key, value))
            {
                return Reject($"repeated key {key}");
            }
        }

        if (owner is null)
        {
            return Reject("bad pid");
        }

        if (keys.TryGetValue("need", out string? need))
        {
            foreach (string needed in need.Split(','))
            {
                if (needed.Length == 0 || !KnownKeys.Contains(needed))
                {
                    return Reject($"needs unimplemented key '{needed}'");
                }
            }
        }

        bool hasArgv = keys.TryGetValue("argv", out string? argvText);
        bool hasClear = keys.TryGetValue("clear", out string? clearText);
        if (hasArgv == hasClear)
        {
            return Reject("needs exactly one of argv and clear");
        }

        if (hasClear)
        {
            if (clearText != "1" || keys.ContainsKey("cwd"))
            {
                return Reject("clear must be 1 and alone");
            }

            return new Result(Outcome.Accepted, new Report(owner.Value, time, null, null, Clear: true), owner, "clear");
        }

        List<string> argv = [];
        foreach (string element in argvText!.Split(','))
        {
            if (!TryDecodeText(element, out string decoded))
            {
                return Reject("argv element is not valid base64 UTF-8 text");
            }

            argv.Add(decoded);
        }

        if (argv.Count == 0 || argv[0].Length == 0)
        {
            return Reject("argv is empty");
        }

        if (argv.Count > MaxArgs)
        {
            return Reject("too many argv elements");
        }

        if (!IsBareCommand(argv[0]) && !IsAbsolutePath(argv[0]))
        {
            return Reject("program is neither a bare command name nor an absolute path");
        }

        string? cwd = null;
        if (keys.TryGetValue("cwd", out string? cwdText))
        {
            if (!TryDecodeText(cwdText, out cwd) || !IsAbsolutePath(cwd))
            {
                return Reject("cwd is not an absolute path");
            }
        }

        return new Result(Outcome.Accepted, new Report(owner.Value, time, argv, cwd, Clear: false), owner, "argv");
    }

    /// <summary>key=value pairs split on ':'; null if any pair is malformed.</summary>
    private static List<(string Key, string Value)>? SplitPairs(string body)
    {
        List<(string, string)> pairs = [];
        foreach (string part in body.Split(':'))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0)
            {
                return null;
            }

            string key = part[..eq];
            string value = part[(eq + 1)..];
            if (!key.All(c => c is >= 'a' and <= 'z') || !value.All(IsValueChar))
            {
                return null;
            }

            pairs.Add((key, value));
        }

        return pairs;
    }

    /// <summary>A key's value from an otherwise malformed body (for time/pid checks).</summary>
    private static string? FindLoose(string body, string key)
    {
        foreach (string part in body.Split(':'))
        {
            if (part.StartsWith(key + "=", StringComparison.Ordinal))
            {
                return part[(key.Length + 1)..];
            }
        }

        return null;
    }

    private static bool IsValueChar(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '.' or ',' or '+' or '/' or '=' or '-';

    private static bool IsPositiveInteger(string s) =>
        s.Length is > 0 and <= 19 && s[0] is >= '1' and <= '9' && s.All(char.IsAsciiDigit);

    /// <summary>Standard base64 (padding optional, but correct if present) of UTF-8 text without control characters.</summary>
    public static bool TryDecodeText(string value, out string text)
    {
        text = string.Empty;
        if (value.Length == 0)
        {
            return true; // an empty argument
        }

        int pad = value.Length - value.TrimEnd('=').Length;
        string core = value.TrimEnd('=');
        if (core.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '+' or '/')) || core.Length % 4 == 1)
        {
            return false;
        }

        int expectedPad = (4 - (core.Length % 4)) % 4;
        if (pad != 0 && pad != expectedPad)
        {
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(core + new string('=', expectedPad));
        }
        catch (FormatException)
        {
            return false;
        }

        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        return !text.Any(IsControl);
    }

    public static bool IsControl(char c) => c is <= '\u001f' or '\u007f' or (>= '\u0080' and <= '\u009f');

    /// <summary>No '/', no '\', no drive letter, does not start with '-'.</summary>
    public static bool IsBareCommand(string s) =>
        s.Length > 0 && s[0] != '-' && !s.Contains('/') && !s.Contains('\\')
        && !(s.Length >= 2 && char.IsAsciiLetter(s[0]) && s[1] == ':');

    public static bool IsAbsolutePath(string s)
    {
        if (OperatingSystem.IsWindows())
        {
            return (s.Length >= 3 && char.IsAsciiLetter(s[0]) && s[1] == ':' && s[2] is '\\' or '/')
                || s.StartsWith(@"\\", StringComparison.Ordinal);
        }

        return s.StartsWith('/');
    }

    /// <summary>A command as one line safe to show: each element quoted, invisible format characters made visible.</summary>
    public static string Display(IEnumerable<string> argv) =>
        string.Join(' ', argv.Select(a => PaneStartup.QuoteForShell(ProgramStatusText.Sanitize(a), "bash")));

    // ----- processes -----------------------------------------------------------

    /// <summary>When a process started (to tell a reused pid apart), or null if it does not exist.</summary>
    public static DateTime? StartTime(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return p.StartTime.ToUniversalTime();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Validates the owning pid where the OS lets us: alive, same user, and
    /// (Linux) the pane's first process or one of its descendants.
    /// </summary>
    public static bool ValidateOwner(int pid, int? paneRootPid, out string reason)
    {
        reason = "ok";
        if (StartTime(pid) is null)
        {
            reason = "owner is not running";
            return false;
        }

        if (OperatingSystem.IsLinux())
        {
            if (LinuxUid(pid) is int uid && LinuxUid(Environment.ProcessId) is int mine && uid != mine)
            {
                reason = "owner runs as another user";
                return false;
            }

            if (paneRootPid is int root && root > 0 && !IsSelfOrDescendant(pid, root))
            {
                reason = "owner is not in this pane";
                return false;
            }
        }

        return true;
    }

    /// <summary>The owner's working directory (Linux), for a report without cwd.</summary>
    public static string? ProcessCwd(int pid)
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        try
        {
            return new DirectoryInfo($"/proc/{pid}/cwd").ResolveLinkTarget(returnFinalTarget: false)?.FullName;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>True when <paramref name="ancestor"/> is <paramref name="pid"/> or above it (Linux).</summary>
    public static bool IsSelfOrDescendant(int pid, int ancestor)
    {
        for (int current = pid, depth = 0; current > 1 && depth < 64; depth++)
        {
            if (current == ancestor)
            {
                return true;
            }

            if (LinuxParent(current) is not int parent)
            {
                return false;
            }

            current = parent;
        }

        return false;
    }

    private static int? LinuxParent(int pid)
    {
        try
        {
            // /proc/PID/stat: "pid (comm) state ppid ..."; comm may contain spaces/parens.
            string stat = File.ReadAllText($"/proc/{pid}/stat");
            string[] rest = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
            return int.Parse(rest[1], CultureInfo.InvariantCulture);
        }
        catch
        {
            return null;
        }
    }

    private static int? LinuxUid(int pid)
    {
        try
        {
            foreach (string line in File.ReadLines($"/proc/{pid}/status"))
            {
                if (line.StartsWith("Uid:", StringComparison.Ordinal))
                {
                    return int.Parse(line.Split('\t', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture);
                }
            }
        }
        catch
        {
        }

        return null;
    }

    /// <summary>Running as root: the protocol is not offered (spec: no resume with elevated rights).</summary>
    public static bool IsElevated =>
        !OperatingSystem.IsWindows() && LinuxUid(Environment.ProcessId) is 0
        || Environment.UserName == "root";

    // ----- resuming --------------------------------------------------------------

    /// <summary>
    /// Writes argv for a shell to read once: one element per line, then a "."
    /// sentinel line (keeps trailing empty arguments). Private (0600), removed
    /// by the shell line right after reading.
    /// </summary>
    public static string WriteArgsFile(IReadOnlyList<string> argv)
    {
        ResumeStore.CreatePrivateDirectory(ResumeStore.Directory);
        string path = Path.Combine(ResumeStore.Directory, $"run-{Guid.NewGuid():N}.args");
        using FileStream stream = ResumeStore.CreatePrivateFile(path);
        using StreamWriter writer = new(stream, new UTF8Encoding(false)) { NewLine = "\n" };
        foreach (string element in argv)
        {
            writer.WriteLine(element);
        }

        writer.WriteLine(".");
        return path;
    }

    /// <summary>
    /// The fixed line typed at the shell's first prompt to run a resumed
    /// command as a foreground job. It reads the arguments from the file as
    /// data (never as shell code), looks the program up on PATH only (not
    /// aliases, functions or builtins), and keeps argv[0] where the shell can.
    /// Null for shells this doesn't support.
    /// </summary>
    public static string? ShellLine(string shellName, string argsFile)
    {
        string f = PaneStartup.QuoteForShell(argsFile, shellName is "fish" ? "fish" : "bash");
        return shellName switch
        {
            "bash" => $" mapfile -t __wc_a < {f}; rm -f {f}; unset '__wc_a[-1]'; "
                + "__wc_p=$(type -P -- \"${__wc_a[0]}\"); "
                + "if [ -n \"$__wc_p\" ]; then (exec -a \"${__wc_a[0]}\" \"$__wc_p\" \"${__wc_a[@]:1}\"); "
                + "else echo \"wraithcairn: ${__wc_a[0]} not found\" >&2; false; fi; unset __wc_a __wc_p",
            "zsh" => $" __wc_a=(\"${{(@f)$(<{f})}}\"); rm -f {f}; __wc_a[-1]=(); "
                + "__wc_p=$(whence -p -- \"$__wc_a[1]\"); "
                + "if [[ -n $__wc_p ]]; then (ARGV0=$__wc_a[1] exec \"$__wc_p\" \"${(@)__wc_a[2,-1]}\"); "
                + "else print -u2 \"wraithcairn: $__wc_a[1] not found\"; false; fi; unset __wc_a __wc_p",
            "fish" => $" set -g __wc_a (cat {f}); rm -f {f}; set -e __wc_a[-1]; "
                + "set -g __wc_p (command -s -- $__wc_a[1]); "
                + "if test -n \"$__wc_p\"; $__wc_p $__wc_a[2..]; "
                + "else; echo \"wraithcairn: $__wc_a[1] not found\" >&2; false; end; set -e __wc_a __wc_p",
            _ => null,
        };
    }

    /// <summary>
    /// A descendant of <paramref name="root"/> running <paramref name="argv"/>
    /// (Linux): the process a resume started. Program name compared by base name.
    /// </summary>
    public static int? FindDescendantRunning(int root, IReadOnlyList<string> argv)
    {
        if (!OperatingSystem.IsLinux() || root <= 0 || argv.Count == 0)
        {
            return null;
        }

        Dictionary<int, List<int>> children = [];
        foreach (string dir in System.IO.Directory.EnumerateDirectories("/proc"))
        {
            if (int.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out int pid)
                && LinuxParent(pid) is int parent)
            {
                (children.TryGetValue(parent, out List<int>? list) ? list : children[parent] = []).Add(pid);
            }
        }

        Queue<int> queue = new([root]);
        while (queue.Count > 0)
        {
            int pid = queue.Dequeue();
            if (pid != root && CommandLine(pid) is { } cmd && Matches(cmd, argv))
            {
                return pid;
            }

            foreach (int child in children.GetValueOrDefault(pid) ?? [])
            {
                queue.Enqueue(child);
            }
        }

        return null;
    }

    /// <summary>Same program (by base name) and arguments; also a script run through its interpreter.</summary>
    private static bool Matches(string[] cmd, IReadOnlyList<string> argv)
    {
        for (int skip = 0; skip <= 1 && skip < cmd.Length; skip++)
        {
            if (cmd.Length - skip == argv.Count
                && Path.GetFileName(cmd[skip]) == Path.GetFileName(argv[0])
                && cmd.Skip(skip + 1).SequenceEqual(argv.Skip(1)))
            {
                return true;
            }
        }

        return false;
    }

    private static string[]? CommandLine(int pid)
    {
        try
        {
            string raw = File.ReadAllText($"/proc/{pid}/cmdline");
            // Each argument ends in NUL; keep empty arguments (only drop the final terminator).
            return raw.Length == 0 ? null : (raw.EndsWith('\0') ? raw[..^1] : raw).Split('\0');
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The user we run as, stored with records (resume only as the same user).</summary>
    public static string CurrentUser =>
        OperatingSystem.IsLinux() && LinuxUid(Environment.ProcessId) is int uid
            ? uid.ToString(CultureInfo.InvariantCulture)
            : Environment.UserName;
}

/// <summary>The "resumePrograms" setting.</summary>
public enum ResumeMode
{
    Always,
    Ask,
    Off,
}

/// <summary>One stored resume record of a pane.</summary>
public sealed class ResumeRecord
{
    public List<string> Argv { get; set; } = [];

    /// <summary>Working directory to resume in (from cwd, or the owner's directory when accepted).</summary>
    public string? Cwd { get; set; }

    /// <summary>True when Cwd came from the report's cwd key: missing at resume = don't resume.</summary>
    public bool CwdRequired { get; set; }

    public int Pid { get; set; }

    public DateTime? PidStart { get; set; }

    public long Time { get; set; }

    public string User { get; set; } = string.Empty;

    /// <summary>Another record of the pane belongs to an ancestor of this owner.</summary>
    public bool HasAncestorRecord { get; set; }

    /// <summary>The owner was the pane's first process (exec pane): resume it as the first process again.</summary>
    public bool FirstProcess { get; set; }

    /// <summary>
    /// The terminal started this record's command and hasn't seen it running
    /// yet. Still set at the next start = the resume failed (or we crashed):
    /// not tried again.
    /// </summary>
    public bool Attempted { get; set; }

    /// <summary>A resumed command was seen running (shell integration), for dropping it when it ends.</summary>
    [JsonIgnore]
    public bool SawRunning { get; set; }

    /// <summary>When the owner was seen gone (kept briefly: it may die just before we do).</summary>
    [JsonIgnore]
    public DateTime? OwnerGoneAt { get; set; }
}

/// <summary>
/// Resume records of one workspace file, keyed by pane id, in
/// resume/NAME-HASH.json under the config folder. The folder is 0700 and
/// the file 0600: a record is a command run later as the user.
/// </summary>
public static class ResumeStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Directory => Path.Combine(AppConfig.ConfigDir, "resume");

    public static string PathFor(string workspacePath)
    {
        string full = Path.GetFullPath(workspacePath);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..12].ToLowerInvariant();
        return Path.Combine(Directory, $"{NamedLayouts.Sanitize(Path.GetFileNameWithoutExtension(full))}-{hash}.json");
    }

    public static Dictionary<string, List<ResumeRecord>> Load(string workspacePath)
    {
        try
        {
            string path = PathFor(workspacePath);
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<Dictionary<string, List<ResumeRecord>>>(File.ReadAllText(path), JsonOptions)
                    ?? [];
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"resume records unreadable: {ex.Message}");
        }

        return [];
    }

    public static void Save(string workspacePath, Dictionary<string, List<ResumeRecord>> records)
    {
        try
        {
            string path = PathFor(workspacePath);
            if (records.Count == 0)
            {
                File.Delete(path);
                return;
            }

            CreatePrivateDirectory(Directory);
            string tmp = path + ".tmp";
            File.Delete(tmp);
            using (FileStream stream = CreatePrivateFile(tmp))
            {
                JsonSerializer.Serialize(stream, records, JsonOptions);
            }

            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"resume records not saved: {ex.Message}");
        }
    }

    public static void CreatePrivateDirectory(string dir)
    {
        if (OperatingSystem.IsWindows())
        {
            System.IO.Directory.CreateDirectory(dir);
            return;
        }

        System.IO.Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>A new file only the user can read and write (0600 from the start).</summary>
    public static FileStream CreatePrivateFile(string path)
    {
        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return new FileStream(path, options);
    }
}
