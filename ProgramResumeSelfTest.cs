using System.Security.Cryptography;
using System.Text;

namespace Wraithcairn;

/// <summary>
/// OSC 7577 report vectors from the spec ("Invalid reports" table and the
/// key rules), run in the app selftest and by `wraithcairn
/// --protocol-selftest` (no display needed). Each line is "name=True/False".
/// </summary>
public static class ProgramResumeSelfTest
{
    private const string Token = "selftest-token-0123456789abcdefABCDEF";
    private const long Now = 1_795_543_200;

    public static string Mac(string body, string token = Token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body + ":" + token))).ToLowerInvariant();

    private static string Signed(string body) => $"{body}:mac={Mac(body)}";

    private static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));

    public static IReadOnlyList<(string Name, bool Pass)> Run()
    {
        List<(string, bool)> results = [];
        string t = Now.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string nvim = "bnZpbQ==";

        void Check(string name, string body, ProgramResume.Outcome expected, Func<ProgramResume.Result, bool>? extra = null, Func<int, long?>? last = null)
        {
            ProgramResume.Result r = ProgramResume.Parse(body, Token, Now, last);
            results.Add((name, r.Outcome == expected && (extra?.Invoke(r) ?? true)));
        }

        // Accepted.
        Check("accept_argv", Signed($"pid=74877:time={t}:argv={nvim},LVM=,{B64("/home/u/s.vim")}"), ProgramResume.Outcome.Accepted,
            r => r.Report!.Argv!.SequenceEqual(["nvim", "-S", "/home/u/s.vim"]) && r.Report.Pid == 74877);
        Check("accept_unpadded_and_empty_arg", Signed($"pid=5:time={t}:argv=bnZpbQ,,eA"), ProgramResume.Outcome.Accepted,
            r => r.Report!.Argv!.SequenceEqual(["nvim", "", "x"]));
        Check("accept_cwd", Signed($"pid=5:time={t}:argv={nvim}:cwd={B64("/tmp")}"), ProgramResume.Outcome.Accepted,
            r => r.Report!.Cwd == "/tmp");
        Check("accept_clear", Signed($"pid=5:time={t}:clear=1"), ProgramResume.Outcome.Accepted, r => r.Report!.Clear);
        Check("accept_unknown_key_ignored", Signed($"pid=5:time={t}:argv={nvim}:future=x"), ProgramResume.Outcome.Accepted);
        Check("accept_need_known", Signed($"pid=5:time={t}:argv={nvim}:need=cwd"), ProgramResume.Outcome.Accepted);
        Check("accept_time_in_window", Signed($"pid=5:time={Now - 59}:argv={nvim}"), ProgramResume.Outcome.Accepted);

        // The spec's table: ignored.
        Check("ignore_bad_mac", $"pid=74877:time={t}:argv={nvim}:mac={new string('0', 64)}", ProgramResume.Outcome.Ignored);
        Check("ignore_no_mac", $"pid=74877:time={t}:argv={nvim}", ProgramResume.Outcome.Ignored);
        string body = $"pid=74877:time={t}:argv={nvim}";
        Check("ignore_mac_not_last", $"mac={Mac(body)}:{body}", ProgramResume.Outcome.Ignored);
        Check("ignore_time_far", Signed($"pid=74877:time=1000000000:argv={nvim}"), ProgramResume.Outcome.Ignored);
        Check("ignore_no_time", Signed($"pid=74877:argv={nvim}"), ProgramResume.Outcome.Ignored);
        Check("ignore_wrong_token", $"{body}:mac={Mac(body, "another-token-0123456789abcdef")}", ProgramResume.Outcome.Ignored);
        Check("ignore_uppercase_mac", $"{body}:mac={Mac(body).ToUpperInvariant()}", ProgramResume.Outcome.Ignored);
        Check("ignore_reserved_query", "?", ProgramResume.Outcome.Ignored);
        Check("ignore_older_than_last", Signed($"pid=9:time={Now - 5}:argv={nvim}"), ProgramResume.Outcome.Ignored,
            last: pid => pid == 9 ? Now : null);
        Check("ignore_huge_time", Signed($"pid=9:time=99999999999999999999:argv={nvim}"), ProgramResume.Outcome.Ignored);

        // The spec's table: rejected (owner known).
        Check("reject_relative_program", Signed($"pid=74877:time={t}:argv=Li9ydW4uc2g="), ProgramResume.Outcome.Rejected,
            r => r.OwnerPid == 74877);
        Check("reject_argv_and_clear", Signed($"pid=74877:time={t}:argv={nvim}:clear=1"), ProgramResume.Outcome.Rejected);
        Check("reject_relative_cwd", Signed($"pid=74877:time={t}:argv={nvim}:cwd=cHJvamVjdA=="), ProgramResume.Outcome.Rejected);
        Check("reject_need_unknown", Signed($"pid=74877:time={t}:argv={nvim}:need=later"), ProgramResume.Outcome.Rejected);

        // More strict-parse rejections.
        Check("reject_repeated_key", Signed($"pid=5:time={t}:argv={nvim}:argv={nvim}"), ProgramResume.Outcome.Rejected);
        Check("reject_empty_argv", Signed($"pid=5:time={t}:argv="), ProgramResume.Outcome.Rejected);
        Check("reject_dash_program", Signed($"pid=5:time={t}:argv={B64("-rf")}"), ProgramResume.Outcome.Rejected);
        Check("reject_newline_arg", Signed($"pid=5:time={t}:argv={nvim},{B64("a\nb")}"), ProgramResume.Outcome.Rejected);
        Check("reject_bad_padding", Signed($"pid=5:time={t}:argv=bnZpbQ="), ProgramResume.Outcome.Rejected);
        Check("reject_invalid_utf8", Signed($"pid=5:time={t}:argv={Convert.ToBase64String([0xff, 0xfe])}"), ProgramResume.Outcome.Rejected);
        Check("reject_malformed_pair", Signed($"pid=5:time={t}:argv={nvim}:junk"), ProgramResume.Outcome.Rejected);
        Check("reject_no_argv_no_clear", Signed($"pid=5:time={t}"), ProgramResume.Outcome.Rejected);
        Check("reject_bad_pid_no_owner", Signed($"pid=0:time={t}:argv={nvim}"), ProgramResume.Outcome.Rejected,
            r => r.OwnerPid is null);

        // Token shape and display escaping.
        string token = ProgramResume.NewToken();
        results.Add(("token_shape", token.Length is >= 22 and <= 64
            && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            && token != ProgramResume.NewToken()));
        results.Add(("display_escapes_bidi", ProgramResume.Display(["echo", "a\u202Eb"]).Contains("<U+202E>", StringComparison.Ordinal)));
        results.Add(("display_quotes", ProgramResume.Display(["echo", "$(reboot)"]) == "echo '$(reboot)'"));

        // Process checks against ourselves.
        results.Add(("owner_self_valid", ProgramResume.ValidateOwner(Environment.ProcessId, null, out _)));
        results.Add(("owner_not_in_pane", !OperatingSystem.IsLinux()
            || !ProgramResume.ValidateOwner(Environment.ProcessId, int.MaxValue - 1, out _)));
        results.Add(("pid_start_known", ProgramResume.StartTime(Environment.ProcessId) is not null));

        // Finding a process a resume started: a child with an empty last argument.
        if (OperatingSystem.IsLinux())
        {
            using System.Diagnostics.Process child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("bash")
            {
                ArgumentList = { "-c", "sleep 3; :", "x", string.Empty },
            })!;
            Thread.Sleep(300);
            int? found = ProgramResume.FindDescendantRunning(Environment.ProcessId, ["/bin/bash", "-c", "sleep 3; :", "x", string.Empty]);
            results.Add(("find_descendant", found == child.Id));
            results.Add(("find_descendant_args_differ", ProgramResume.FindDescendantRunning(Environment.ProcessId, ["bash", "-c", "sleep 3; :", "x"]) is null));
            child.Kill();
        }

        return results;
    }

    /// <summary>Prints "SELFTEST resume_vectors=True failed=" etc.; returns all passed.</summary>
    public static bool Print(string prefix = "SELFTEST ")
    {
        IReadOnlyList<(string Name, bool Pass)> results = Run();
        string[] failed = results.Where(r => !r.Pass).Select(r => r.Name).ToArray();
        Console.WriteLine($"{prefix}resume_vectors={failed.Length == 0} count={results.Count} failed={string.Join(',', failed)}");
        return failed.Length == 0;
    }
}
