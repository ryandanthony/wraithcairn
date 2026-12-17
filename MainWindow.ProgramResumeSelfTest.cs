using RoyalTerminal.Avalonia.Controls;

namespace Wraithcairn;

/// <summary>
/// Selftest for the Program Resume Protocol (OSC 7577) across a restart:
/// the first run starts a small reporting script in a pane and quits with it
/// running; the restore run checks that the pane came back running it with
/// the reported arguments (an empty one included).
/// </summary>
public sealed partial class MainWindow
{
    private const string ResumeMarker = "wcresume-marker";

    /// <summary>
    /// The script reports how to resume itself (with "resumed-arg" and an
    /// empty argument), prints what it got, and keeps running. Plain bash:
    /// base64 + sha256sum, the token on stdin only.
    /// </summary>
    private static string ResumeScriptPath => Path.Combine(AppConfig.ConfigDir, "resume-selftest.sh");

    private const string ResumeScript = """
        #!/usr/bin/env bash
        b64() { printf '%s' "$1" | base64 | tr -d '\n'; }
        self=$(readlink -f "$0")
        body="pid=$$:time=$(date +%s):argv=$(b64 "$self"),$(b64 resumed-arg),$(b64 ''):cwd=$(b64 "$PWD")"
        mac=$(printf '%s:%s' "$body" "$OSC7577_TOKEN" | sha256sum | cut -d' ' -f1)
        printf '\e]7577;%s:mac=%s\e\\' "$body" "$mac"
        echo "wcresume-marker args=[$*] count=$# token_len=${#OSC7577_TOKEN} cwd=$PWD"
        while :; do sleep 1; done
        """;

    private const string ShortLivedReporter = """
        b64() { printf '%s' "$1" | base64 | tr -d '\n'; }; body="pid=$$:time=$(date +%s):argv=$(b64 sleep),$(b64 99)"; printf '\e]7577;%s:mac=%s\e\\' "$body" "$(printf '%s:%s' "$body" "$OSC7577_TOKEN" | sha256sum | cut -d' ' -f1)"; sleep 2
        """;

    private async Task RunProgramResumeSelfTestAsync(bool restored)
    {
        try
        {
            async Task<bool> WaitFor(Func<bool> condition, int tenths = 60)
            {
                for (int i = 0; i < tenths && !condition(); i++)
                {
                    await Task.Delay(100);
                }

                return condition();
            }

            if (_activeWorkspace is not { } ws)
            {
                Console.WriteLine("SELFTEST resume=False (no workspace)");
                return;
            }

            if (OperatingSystem.IsWindows())
            {
                Console.WriteLine("SELFTEST resume=skipped (Windows: no POSIX shell line yet)");
                return;
            }

            List<ResumeRecord> RecordsOf(TerminalControl pane) =>
                FindTab(pane) is { } t && t.Nodes.TryGetValue(pane, out TerminalPaneNode? n)
                && ResumeRecordsOf(t.Workspace).TryGetValue(n.Id, out List<ResumeRecord>? l) ? l : [];

            if (!restored)
            {
                // Short-lived owner: its record goes once it exits (+ grace).
                if (ActiveTab()?.Active is { } statusPane)
                {
                    statusPane.SendInput($"bash -c '{ShortLivedReporter.Trim().Replace("'", "'\\''", StringComparison.Ordinal)}' # {Guid.NewGuid():N}\n");
                    bool recorded = await WaitFor(() => RecordsOf(statusPane).Any(r => r.Argv.SequenceEqual(["sleep", "99"])));
                    bool dropped = await WaitFor(() => RecordsOf(statusPane).Count == 0, 100);
                    Console.WriteLine($"SELFTEST resume_record_accepted={recorded} owner_exit_drops={dropped}");
                }

                // Long-lived owner in the "tmp" layout, left running for the restore run.
                File.WriteAllText(ResumeScriptPath, ResumeScript.ReplaceLineEndings("\n") + "\n");
                File.SetUnixFileMode(ResumeScriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                Tab? layout = Layouts.FirstOrDefault(l => l.Name == "tmp") ?? Layouts.LastOrDefault();
                if (layout?.Active is not { } pane)
                {
                    Console.WriteLine("SELFTEST resume_saved=False (no pane)");
                    return;
                }

                await WaitFor(() => _panes.TryGetValue(pane, out PaneInfo? i) && i.PromptSeen);
                pane.SendInput($"{PaneStartup.QuoteForShell(ResumeScriptPath, _shell.ShellName)} first-run\n");
                bool saved = await WaitFor(() => RecordsOf(pane).Any(r => r.Argv.Count == 3 && r.Argv[1] == "resumed-arg" && r.Argv[2].Length == 0));
                string file = ResumeStore.PathFor(ws.Path);
                bool privateFile = !OperatingSystem.IsWindows() && File.Exists(file)
                    && File.GetUnixFileMode(file) == (UnixFileMode.UserRead | UnixFileMode.UserWrite)
                    && File.GetUnixFileMode(ResumeStore.Directory) == (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                await Task.Delay(500);
                bool tokenSet = TryReadScreenText(pane, out string screen)
                    && screen.Replace("\n", string.Empty, StringComparison.Ordinal).Contains("token_len=43", StringComparison.Ordinal);
                Console.WriteLine($"SELFTEST resume_saved={saved} private_file={privateFile} token_env={tokenSet}");
                return;
            }

            // Restore run: some pane runs the script again with exactly the
            // reported arguments (the empty one included), checked in /proc.
            string[] expected = [ResumeScriptPath, "resumed-arg", string.Empty];
            TerminalControl? resumed = null;
            bool came = await WaitFor(() =>
            {
                resumed = AllLayouts.SelectMany(l => l.Nodes.Keys).FirstOrDefault(pane =>
                    pane.Pty?.ChildPid is int root && ProgramResume.FindDescendantRunning(root, expected) is not null);
                return resumed is not null;
            }, 150);

            // It reported again on start: a live record owned by its pid.
            bool rereported = resumed is not null
                && await WaitFor(() => RecordsOf(resumed).Any(r => r.Pid > 0 && !r.Attempted), 60);
            Console.WriteLine($"SELFTEST resume_restored={came} rereported={rereported}");
            if (!came)
            {
                foreach ((TerminalControl pane, TerminalPaneNode node) in AllLayouts.SelectMany(l => l.Nodes))
                {
                    bool read = TryReadScreenText(pane, out string text);
                    string flat = text.Replace("\n", "\u23ce", StringComparison.Ordinal);
                    Console.WriteLine($"SELFTEST resume_screen {node.Id} root={pane.Pty?.ChildPid} read={read} {flat[Math.Max(0, flat.Length - 300)..]}");
                    if (pane.Pty?.ChildPid is int r && OperatingSystem.IsLinux())
                    {
                        using System.Diagnostics.Process ps = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ps", $"-o pid=,args= --ppid {r}") { RedirectStandardOutput = true })!;
                        Console.WriteLine($"SELFTEST resume_children {node.Id}: {ps.StandardOutput.ReadToEnd().Trim().Replace('\n', ';')} expected={string.Join('|', expected)}");
                    }
                }
            }

            if (resumed is not null)
            {
                // Ctrl+C ends it (no clear sent): the owner exiting drops the record.
                resumed.SendInput("\u0003");
                bool gone = await WaitFor(() => RecordsOf(resumed).Count == 0, 100);
                Console.WriteLine($"SELFTEST resume_owner_exit_drops={gone}");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SELFTEST resume=False ({ex.GetType().Name}: {ex.Message})");
        }
    }
}
