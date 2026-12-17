#!/usr/bin/env python3
"""Builds index.html: the UI polish concepts as static HTML mockups.

    python3 design/ui-polish/build.py            # writes index.html next to this file
    python3 design/ui-polish/build.py --png DIR  # also renders each concept to DIR/*.png (needs google-chrome)

Open index.html in a browser. Add ?clean to the URL (or press n) to hide the
yellow callouts. Everything is plain HTML + mockups.css, so small tweaks can
also be made by hand in index.html.
"""
import pathlib
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent

# Glyphs as the app would draw them. Blocked uses a text pause sign (not the
# emoji U+23F8, which renders as a colored emoji box in many fonts).
BLOCKED, ERROR, WORKING, DONE, RESUME, RESUMED = "\u2016", "\u2717", "\u25d0", "\u2713", "\u27f2", "\u21bb"

MENU = "<div class=menu>" + "".join(f"<span>{m}</span>" for m in "Shell Edit Workspaces Layouts View Pane Help".split()) + "</div>"
PROMPT = "<span class=pr> ryan </span><span class=pr style='filter:brightness(.85)'> {cwd} </span> "


def strip(active_layout="status"):
    def lay(name, badge=""):
        on = " on" if name == active_layout else ""
        return f"<div class='lay{on}'><span class=grow>{name}</span>{badge}</div>"

    return (
        "<div class=strip>"
        "<div class=ws><span class=tw>\u25be</span><span class=grow>default</span></div>"
        + lay("status", f"<span class='badge ac'>{WORKING}</span>")
        + lay("background", f"<span class='badge wa'>{BLOCKED}</span>")
        + lay("scratch")
        + f"<div class='ws inactive'><span class=tw>\u25b8</span><span class=grow>ci-watch</span><span class='badge er'>{ERROR}</span></div>"
        + "<div class='ws inactive'><span class=tw>\u25b8</span><span class=grow>notes</span></div>"
        + "<div class=add>+</div></div>"
    )


def pane(title, ctx, chips="", term="", cls="", prog=None, style=""):
    line = f"<div class=prog style='width:{prog}%'></div>" if prog is not None else ""
    return (
        f"<div class='pane {cls}' style='{style}'><div class=hdr><span class=grip>\u283f</span>"
        f"<span class=title>{title}</span><span class=ctx>{ctx}</span><span class=chips>{chips}</span>{line}</div>"
        f"<div class=term>{term}</div></div>"
    )


def chip(kind, glyph, label, msg=""):
    m = f" <span class=m>\u00b7 {msg}</span>" if msg else ""
    return f"<span class='chip {kind}'>{glyph} {label}{m}</span>"


T_DEPLOY = (PROMPT.format(cwd="~/code/infra") + "scripts/deploy.sh v2.4.1\n<span class=dim># Deploying v2.4.1</span>\n"
            "  us-east   pushing image   <span class=ac>\u2588\u2588\u2588\u2588\u2588\u2588\u2588\u2588\u2591\u2591\u2591\u2591\u2591\u2591\u2591\u2591\u2591\u2591\u2591\u2591</span> 40%\n"
            "  eu-west   <span class=wa>waiting for approval</span>\n  ap-south  queued\n")
T_TF = (PROMPT.format(cwd="~/code/infra/prod") + "terraform apply\n\nTerraform will perform the following actions:\n\n"
        "  <span class=ok>+</span> aws_s3_bucket.logs\n  <span class=ok>+</span> aws_iam_role.ci\n  <span class=ok>+</span> aws_iam_policy.ci\n"
        "  <span class=wa>~</span> aws_lambda_function.api\n\nPlan: 3 to add, 1 to change, 0 to destroy.\n\n"
        "Do you want to perform these actions? [y/N] <span class=cur> </span>")
T_RESUMED = ("<span class=dim># reported: demo-program-resume.sh program my-session --resumed</span>\n"
             "my-session  <b class=ok>RESUMED</b>  tick 12  (Ctrl+C to end for good)")
T_SHELL = PROMPT.format(cwd="~") + "<span class=cur> </span>"

STATUSBAR = (
    f"<div class=status><span class='pill b'>{BLOCKED} 1 needs you</span><span class='pill e'>{ERROR} 1 failed</span>"
    f"<span class='pill w'>{WORKING} 2 working</span><span class='pill d'>{DONE} 1 done</span><span class=kbd>Ctrl+Shift+J</span>"
    "<span class=right>~/code/wraithcairn \u00b7 3 panes \u00b7 layout status</span></div>"
)


def note(n, left, top, text):
    return f"<div class=note data-n={n} style='left:{left}px;top:{top}px'>{text}</div>"


def overview(notes=True, popup=False):
    grid = "<div class=panes style='grid-template-columns:1.15fr 1fr;grid-template-rows:1fr 1fr'>"
    grid += pane("deploy", "~/code/infra", chip("w", WORKING, "deploy", "Pushing image 40%"), T_DEPLOY, prog=40)
    grid += pane("resume-demo", "~/code/wraithcairn",
                 f"<span class=ico title='resumes after a restart'>{RESUME}</span>" + chip("r", RESUMED, "resumed")
                 + chip("w", WORKING, "resume-demo", "my-session tick 12"),
                 T_RESUMED, "focus", style="grid-row:span 2")
    grid += pane("terraform", "~/code/infra/prod",
                 chip("b", BLOCKED, "terraform needs approval", "Apply 3 to add, 1 to change?"), T_TF, "warnb")
    grid += "</div>"
    n = ""
    if notes:
        n = (note("A", 14, 262, "Layouts nested under the shown workspace, each with its own badge. Click to switch.")
             + note("B", 470, 130, "Status chip on the right of the header; working draws a 2px progress line under it")
             + note("B", 420, 560, "Blocked / error: the pane border takes the status color until you press a key in it")
             + note("D", 980, 140, f"{RESUME} = this program comes back after a restart. {RESUMED} resumed fades after 10 s")
             + note("C", 30, 728, "Attention summary: click for the list. Ctrl+Shift+J jumps to the next pane that needs you")
             + note("E", 1080, 728, "Plain context instead of the engine / path dump"))
    pop = ""
    if popup:
        def row(glyph, path, msg, key="", sel=False):
            return f"<div class='row{' sel' if sel else ''}'><span class=badge>{glyph}</span><span class=path>{path}</span><span>{msg}</span>{key}</div>"

        pop = ("<div class=pop><h4>NEEDS YOU</h4>"
               + row(f"<span class=wa>{BLOCKED}</span>", "default \u203a background \u203a <b>terraform</b>",
                     "Apply 3 to add, 1 to change, 0 to destroy?", "<span class=kbd>Enter</span>", True)
               + "<h4>FAILED</h4>" + row(f"<span class=er>{ERROR}</span>", "ci-watch \u203a ci \u203a <b>cargo</b>", "error[E0308]: mismatched types")
               + "<h4>WORKING</h4>" + row(f"<span class=ac>{WORKING}</span>", "default \u203a status \u203a <b>deploy</b>", "Pushing image \u00b7 40%")
               + row(f"<span class=ac>{WORKING}</span>", "default \u203a status \u203a <b>resume-demo</b>", "my-session tick 12")
               + "<h4>DONE</h4>" + row(f"<span class=ok>{DONE}</span>", "default \u203a scratch \u203a <b>rsync</b>", "Photos synced")
               + "</div>")
    return f"<div class=win>{MENU}<div class=main>{strip()}{grid}</div>{STATUSBAR}{n}{pop}</div>"


def resume_ask():
    def ask_pane(title, cmd, cwd):
        bar = (f"<div class=askbar><span class=ac>{RESUME}</span><span>Resume</span><code>{cmd}</code><span class=dim>in {cwd}</span>"
               "<span style='margin-left:auto'></span><span class='btn p'>Resume</span><span class=btn>Skip</span></div>")
        return (f"<div class=pane><div class=hdr><span class=grip>\u283f</span><span class=title>{title}</span>"
                f"<span class=ctx>{cwd}</span></div>{bar}<div class=term>{T_SHELL}</div></div>")

    grid = "<div class=panes style='grid-template-columns:1fr 1fr;grid-template-rows:1fr 1fr'>"
    grid += ask_pane("nvim", "nvim -S ~/.local/state/nvim/sessions/8f2c1d.vim", "~/code/wraithcairn")
    grid += ask_pane("claude", "claude --resume 01JFQ7\u2026", "~/code/mise")
    grid += ask_pane("lazygit", "lazygit", "~/code/dottie")
    grid += pane("shell", "~", "", T_SHELL)
    grid += "</div>"
    banner = (f"<div class=banner><span class=ac style='font-size:15px'>{RESUME}</span>"
              "<span><b>3 programs</b> were running when wraithcairn closed and can be resumed</span>"
              "<span class=sp></span><span class='btn p'>Resume all</span><span class=btn>Skip all</span></div>")
    status = (f"<div class=status><span class='pill w'>{RESUME} 3 to resume</span>"
              "<span class=right>~ \u00b7 4 panes \u00b7 layout scratch</span></div>")
    notes = (note("D", 900, 230, "One band for the whole restore when several panes ask; it goes away once every pane is answered")
             + note("D", 300, 150, "Per-pane bar in theme colors; the command shown escaped, in mono"))
    return f"<div class=win>{MENU}{banner}<div class=main>{strip('scratch')}{grid}</div>{status}{notes}</div>"


def top_variant():
    tabs = (f"<div class=topstrip><div class='ttab on'><span class=grow>default</span><span class='badge wa'>{BLOCKED}</span><span class=dim>\u00d7</span></div>"
            f"<div class=ttab><span class=grow>ci-watch</span><span class='badge er'>{ERROR}</span></div>"
            "<div class=ttab><span class=grow>notes</span></div><div class=add>+</div></div>")
    lays = ("<div class=laybar><span class=dim style='font-size:10.5px;letter-spacing:.06em;margin-right:4px'>LAYOUTS</span>"
            f"<span class='lchip on'>status <span class=ac>{WORKING}</span></span><span class=lchip>background <span class=wa>{BLOCKED}</span></span>"
            "<span class=lchip>scratch</span><span class=lchip>+</span></div>")
    grid = "<div class=panes style='grid-template-columns:1.15fr 1fr'>"
    grid += pane("deploy", "~/code/infra", chip("w", WORKING, "deploy", "Pushing image 40%"), T_DEPLOY, prog=40)
    grid += pane("resume-demo", "~/code/wraithcairn", f"<span class=ico>{RESUME}</span>" + chip("w", WORKING, "resume-demo"), T_RESUMED, "focus")
    grid += "</div>"
    notes = note("A", 420, 70, "Alternative: workspace tabs on top + a slim layout chip bar (also what tabPosition top/bottom would use)")
    return f"<div class=win>{MENU}{tabs}{lays}<div class=main>{grid}</div>{STATUSBAR}{notes}</div>"


CONCEPTS = [
    ("overview", "1 \u00b7 Overview (dark theme)",
     "<b>A</b> layouts nested in the strip, each with a badge \u00b7 <b>B</b> status chip on the right of each pane header, "
     "a progress line, and a colored border while a pane is blocked or failed \u00b7 <b>C</b> attention summary in the status bar \u00b7 "
     f"<b>D</b> {RESUME} marks panes that come back after a restart, {RESUMED} after one did \u00b7 <b>E</b> a quiet status bar.",
     "theme-dark", overview()),
    ("attention", "2 \u00b7 Attention list",
     "Click the summary in the status bar (or Ctrl+Shift+J to jump straight to the next one). Grouped by urgency, "
     "each row says where it is (workspace \u203a layout \u203a pane); Enter switches workspace, layout and focus.",
     "theme-dark", overview(notes=False, popup=True)),
    ("resume-ask", "3 \u00b7 Restore with resumePrograms = ask",
     "Per-pane bars restyled in theme colors, plus one banner with Resume all / Skip all when several panes ask. "
     "With the default (always) none of this shows; panes just come back with the \u21bb resumed chip.",
     "theme-dark", resume_ask()),
    ("top-variant", "4 \u00b7 Alternative for layouts: tabs on top + layout bar",
     "Instead of nesting layouts in the side strip: workspace tabs on top and a slim layout chip bar under them. "
     "The same chip bar is what tabPosition top / bottom would use either way.",
     "theme-dark", top_variant()),
    ("light", "5 \u00b7 Same UI from a light theme",
     "Concept <b>F</b>: every color comes from the terminal theme (accent, warn, error, ok from its ANSI blue, yellow, red, green), "
     "so chips, badges and borders stay readable on light themes instead of using fixed Catppuccin colors.",
     "theme-light", overview(notes=False)),
]


def build():
    toc = "".join(f"<a href='#{cid}'>{title}</a>" for cid, title, *_ in CONCEPTS)
    sections = "".join(
        f"<section id='{cid}'><h2>{title}</h2><div class=why>{why}</div><div class='{theme}'>{body}</div></section>"
        for cid, title, why, theme, body in CONCEPTS)
    current = ("<section id=current><h2>0 \u00b7 Today, for comparison</h2>"
               "<div class=why>Status is a colored prefix in the header text; layouts only exist in the Layouts menu; "
               "the ask bar uses fixed colors; the status bar shows engine and file paths.</div>"
               "<div class=before><figure><img src='current-status.png'><figcaption>Pane status today (OSC 7501)</figcaption></figure>"
               "<figure><img src='current-ask-bar.png'><figcaption>Resume ask bar today (OSC 7577)</figcaption></figure></div></section>")
    return f"""<!doctype html>
<html><head><meta charset=utf-8><title>wraithcairn UI polish mockups</title>
<link rel=stylesheet href=mockups.css></head>
<body><script>if(location.search.includes('clean'))document.body.classList.add('clean');
addEventListener('keydown',e=>{{if(e.key==='n')document.body.classList.toggle('clean')}});</script>
<div class=page-head><h1>wraithcairn UI polish: concepts</h1>
<p>Static mockups for making program status (OSC 7501) and resume (OSC 7577) visible at a glance.
Yellow callouts are annotations, not UI (press <b>n</b> or add <code>?clean</code> to hide them).
Generated by <code>build.py</code>; terminal text is illustrative.
For a clickable version with three looks, open <a href='prototype.html'>prototype.html</a>.</p>
<div class=toc><a href='#current'>0 \u00b7 Today</a>{toc}</div></div>
{current}{sections}
</body></html>
"""


def render_png(out_dir: pathlib.Path):
    out_dir.mkdir(parents=True, exist_ok=True)
    for cid, *_ in CONCEPTS:
        page = HERE / f".shot-{cid}.html"
        cid_section = next(c for c in CONCEPTS if c[0] == cid)
        page.write_text(f"<!doctype html><html><head><meta charset=utf-8><link rel=stylesheet href=mockups.css></head>"
                        f"<body><div class='{cid_section[3]}'>{cid_section[4]}</div></body></html>")
        subprocess.run(["google-chrome", "--headless=new", "--disable-gpu", "--hide-scrollbars", "--window-size=1420,880",
                        f"--screenshot={out_dir / (cid + '.png')}", page.as_uri()], check=False,
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        page.unlink()


if __name__ == "__main__":
    (HERE / "index.html").write_text(build())
    print(HERE / "index.html")
    if "--png" in sys.argv:
        render_png(pathlib.Path(sys.argv[sys.argv.index("--png") + 1]))
