using System.Text;
using Avalonia.Input;
using Avalonia.Interactivity;
using RoyalTerminal.Avalonia.Controls;
using RoyalTerminal.Terminal;

namespace Wraithcairn;

/// <summary>Selftest for the Program Status Protocol (OSC 7501) display.</summary>
public sealed partial class MainWindow
{
    private static string Osc7501Printf(string pairs) => $"printf '\\033]7501;{pairs}\\033\\\\'";

    private static string B64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    /// <summary>
    /// A real shell in a pane prints OSC 7501 reports; checks the header,
    /// the roll-up onto a hidden layout (Layouts menu + workspace tab badge),
    /// acknowledgement by a key press, the prompt dropping working records,
    /// hostile text escaping, and the feature detection reply.
    /// </summary>
    private async Task RunProgramStatusSelfTestAsync()
    {
        try
        {
            if (ActiveTab() is not { Active: { } pane } layout || !_panes.TryGetValue(pane, out PaneInfo? info))
            {
                Console.WriteLine("SELFTEST program_status=False (no pane)");
                return;
            }

            async Task<bool> WaitFor(Func<bool> condition, int tenths = 50)
            {
                for (int i = 0; i < tenths && !condition(); i++)
                {
                    await Task.Delay(100);
                }

                return condition();
            }

            await WaitFor(() => info.PromptSeen);

            // working, while the command still runs (a prompt would drop it).
            pane.SendInput($"{Osc7501Printf($"state=working:app=selftest:progress=40:msg={B64("Building things")}")}; sleep 3 # st-{Guid.NewGuid():N}\n");
            bool working = await WaitFor(() => info.Status.Level == StatusLevel.Working);
            string workingText = info.Header.StatusText;
            bool workingShown = workingText.Contains("selftest", StringComparison.Ordinal)
                && workingText.Contains("40%", StringComparison.Ordinal)
                && workingText.Contains("Building things", StringComparison.Ordinal);

            // The next prompt drops it (RoyalTerminal, OSC 133 A).
            bool droppedAtPrompt = await WaitFor(() => info.Status.Level == StatusLevel.None, 60);
            Console.WriteLine($"SELFTEST status_working={working && workingShown} dropped_at_prompt={droppedAtPrompt} text={workingText.Trim()}");

            // blocked with a bidi override: shown escaped.
            pane.SendInput($"{Osc7501Printf($"state=blocked:kind=permission:app=selftest:msg={B64("Approve \u202Eexe.txt")}")}; sleep 2 # st-{Guid.NewGuid():N}\n");
            bool blocked = await WaitFor(() => info.Status.Level == StatusLevel.Blocked);
            bool escaped = info.Header.StatusText.Contains("<U+202E>", StringComparison.Ordinal)
                && !info.Header.StatusText.Contains('\u202E');
            bool kindShown = info.Header.StatusText.Contains("needs approval", StringComparison.Ordinal);
            Console.WriteLine($"SELFTEST status_blocked={blocked && kindShown} bidi_escaped={escaped}");

            // Soft look: the card's ring turns warn, the status bar counts it.
            bool ringWarn = info.Frame.Ring == PaneRing.Warn;
            bool countedBlocked = _status.CountsText.Contains("1 needs you", StringComparison.Ordinal);
            Console.WriteLine($"SELFTEST ui_ring_warn={ringWarn} ui_count_blocked={countedBlocked} counts=\"{_status.CountsText}\"");
            await WaitFor(() => info.Status.Level == StatusLevel.None, 60);

            // A control character in msg discards the whole report.
            pane.SendInput($"{Osc7501Printf($"state=error:app=selftest:msg={B64("a\nb")}")} # st-{Guid.NewGuid():N}\n");
            await Task.Delay(800);
            bool controlRefused = info.Status.Level == StatusLevel.None;

            // done survives the prompt.
            pane.SendInput($"{Osc7501Printf($"state=done:app=selftest:msg={B64("All done")}")} # st-{Guid.NewGuid():N}\n");
            bool done = await WaitFor(() => info.Status.Level == StatusLevel.Done);
            await Task.Delay(800);
            bool doneSurvives = info.Status.Level == StatusLevel.Done;
            Console.WriteLine($"SELFTEST status_done={done} done_survives_prompt={doneSurvives} control_refused={controlRefused}");

            // Roll-up: with the done pane's layout hidden, the Layouts menu and
            // the (active) workspace tab carry a badge.
            Tab? other = Layouts.FirstOrDefault(l => !ReferenceEquals(l, layout));
            if (other is not null)
            {
                SwitchToLayout(other);
                await Task.Delay(300);
                int index = _activeWorkspace is { } ws ? _workspaces.IndexOf(ws) : -1;
                bool menuBadge = LayoutMenuBadge(layout).StartsWith(ProgramStatusView.GlyphOf(StatusLevel.Done), StringComparison.Ordinal);
                bool tabBadge = index >= 0 && _tabStrip.Badges.ElementAtOrDefault(index) is { Level: StatusLevel.Done };
                SwitchToLayout(layout);
                await Task.Delay(300);
                bool tabCleared = index >= 0 && _tabStrip.Badges.ElementAtOrDefault(index) is { IsNotable: false };
                Console.WriteLine($"SELFTEST status_rollup layout_menu={menuBadge} workspace_tab={tabBadge} shown_clears={tabCleared}");

                // Nested layouts in the strip carry the badge of the hidden one.
                SwitchToLayout(other);
                await Task.Delay(300);
                int doneIndex = Layouts.IndexOf(layout);
                bool nested = _tabStrip.LayoutControls.Count == Layouts.Count
                    && _tabStrip.LayoutBadges.ElementAtOrDefault(doneIndex) is { Level: StatusLevel.Done };

                // Ctrl+Shift+J from the other layout brings the done pane back.
                JumpToNextAttention();
                await Task.Delay(300);
                bool jumped = ReferenceEquals(CurrentLayout, layout) && ReferenceEquals(ActiveTab()?.Active, pane);

                // The attention list (status bar click) lists it; Enter jumps there.
                SwitchToLayout(other);
                await Task.Delay(300);
                ShowAttentionList(_status);
                await Task.Delay(200);
                bool listed = _attention.IsOpen && _attention.Entries.Any(e => ReferenceEquals(e.Target, pane) && e.Level == StatusLevel.Done);
                _attention.ChooseSelected();
                await Task.Delay(300);
                bool listJumped = !_attention.IsOpen && ReferenceEquals(CurrentLayout, layout);
                Console.WriteLine($"SELFTEST ui_nested_layouts={nested} ui_jump={jumped} ui_attention_list={listed && listJumped}");
            }
            else
            {
                Console.WriteLine("SELFTEST status_rollup=skipped (one layout)");
            }

            // Header chip and status bar count for done; the ☰ panel shows every group.
            bool chip = info.Header.StatusText.Contains("All done", StringComparison.Ordinal);
            bool countedDone = _status.CountsText.Contains("1 done", StringComparison.Ordinal);
            bool context = _status.ContextText.Contains(layout.Name, StringComparison.Ordinal);
            ShowMenuPanel(MenuAnchor);
            await Task.Delay(200);
            bool panel = _menuPanel.IsOpen && _menuPanel.Rows.Count == _menuGroups.Count && _menuPanel.Rows.Values.All(r => r.Count > 0);
            _menuPanel.Close();
            Console.WriteLine($"SELFTEST ui_chip={chip} ui_count_done={countedDone} ui_context={context} ui_menu_panel={panel && !_menuPanel.IsOpen}");

            // A key in the pane acknowledges done.
            pane.Focus();
            pane.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = KeyDownEvent,
                Route = RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
                Key = Key.A,
                KeyModifiers = KeyModifiers.None,
                Source = pane,
            });
            pane.SendInput("\u0015"); // drop the typed 'a'
            bool acked = await WaitFor(() => info.Status.Level == StatusLevel.None, 20);
            Console.WriteLine($"SELFTEST status_ack_on_key={acked}");

            // Clear Status (pane menu) hides even a working record; all quiet after.
            pane.SendInput($"{Osc7501Printf($"state=working:app=selftest:msg={B64("Long job")}")}; sleep 1 # st-{Guid.NewGuid():N}\n");
            bool workingAgain = await WaitFor(() => info.Status.Level == StatusLevel.Working);
            ClearProgramStatus(pane);
            bool cleared = info.Status.Level == StatusLevel.None
                && _status.CountsText.Contains("all quiet", StringComparison.Ordinal);
            await WaitFor(() => info.PromptSeen, 60);
            Console.WriteLine($"SELFTEST ui_clear_status={workingAgain && cleared}");

            // Feature detection reply (the program reads it from its tty).
            string reply = Path.Combine(Path.GetTempPath(), $"wraithcairn-7501-{Guid.NewGuid():N}");
            pane.SendInput($"stty raw -echo min 0 time 10; printf '\\033]7501;?\\033\\\\'; dd bs=256 count=1 2>/dev/null | od -An -c > {reply}; stty sane\n");
            bool replied = await WaitFor(() => File.Exists(reply) && new FileInfo(reply).Length > 0 && File.ReadAllText(reply).Contains("7   5   0   1", StringComparison.Ordinal), 40);
            string replyText = File.Exists(reply) ? File.ReadAllText(reply).Replace("\n", " ", StringComparison.Ordinal).Trim() : "(none)";
            Console.WriteLine($"SELFTEST status_query_reply={replied} reply={ProgramStatusText.Shorten(System.Text.RegularExpressions.Regex.Replace(replyText, @"\s+", " "), 120)}");
            File.Delete(reply);
            pane.SendInput($"{Osc7501Printf("state=clear")}\n");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SELFTEST program_status=False ({ex.GetType().Name}: {ex.Message})");
        }
    }
}
