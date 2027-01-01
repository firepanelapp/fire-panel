# Fire Panel

**[Website](https://firepanelapp.github.io/fire-panel/)** | **[Download](https://github.com/firepanelapp/fire-panel/releases/latest)** | **[Guide](https://firepanelapp.github.io/fire-panel/guide.html)** | **[Report a problem](https://github.com/firepanelapp/fire-panel/issues)**

![Fire Panel: a PC's temperatures, frame rate and more over moving flames](docs/img/share.jpg)

Your PC's numbers over moving flames, on a 3.5 inch USB screen (Turing / TURZX, the model that Windows lists as USB\VID_1A86&PID_5722\USB35INCHIPSV2; other screens share the first two numbers), in a window or on any monitor that Windows shows as a display, whatever the cable. Four more small USB screens are experimental and not yet tried on real ones: the older 3.5 inch Turing (USB35INCHIPS), the 3.5 inch XuanFang, and WeAct 3.5 and 0.96 inch. For Windows 10 and 11, 64-bit. Free, no account, no ads, no tracking.

It is a beta. It has been tested heavily in simulations, but only a little on real PCs so far.

## A campfire for your AI team

In Settings, choose Style, then AI team. Switch on the AI team page, pick up to four programs and give them names if you like. Press Apply, then use the remote arrows to find AI team and press Apply again to show it. You can also choose it for a monitor under Screens.

Each little fire burns while its program is open and a session file changed in the last three minutes. Older changes show as embers. A closed program has dark coals. The time is the age of the last file change. Two dashes mean there is no reliable reading. Long tasks can look quiet, and a finished task can keep its flame for three minutes.

Claude Code and Claude desktop share one choice. The other choices are Codex, Antigravity and DeepSeek Harness. Ordinary Claude desktop chats may leave no suitable activity time. The page is off by default. It checks only running programs and file times on this PC, opens no session files and sends nothing online.

## Safe and stable

- **No malware, nothing hidden:** we put no viruses, spyware, ads or hidden programs in it, and all the code is here to check.
- **Your personal info is safe:** no account, and it never asks for your name, email, passwords or payment details. It does not look through your documents, photos or browser, and does not record what you type.
- **You decide what goes online:** a few small requests, such as the weather and the check for a new version. Every request that runs by itself can be switched off, see [Privacy](https://firepanelapp.github.io/fire-panel/privacy.html).
- **Your hardware is safe:** from the PC's parts it only reads numbers, such as temperatures and speeds. The only thing it controls is the small USB screen. It never overclocks and never changes fans, voltages or power limits.
- **Tested heavily:** we run more than 600 automatic checks before a new version goes out, many of them on simulated PCs, screens and Windows installations.
- **Checked updates:** when it updates itself, it checks our signature first and refuses a file that was changed.
- **Fast and accurate, even under load:** temperatures, load and frame rate come straight from your PC, refresh every second and are on your screen moments later. In heavy games the numbers come first, and the flames make room for them.
- **Stable:** built to run steadily all day. If the USB screen drops out, it normally brings it back by itself.

The driver change for the USB screen and the driver for the processor's temperature go deeper into Windows. Setup shows you both and lets you leave them out. Only if the PC already has the temperature driver, Fire Panel uses it.

![Fire Panel Remote: the picture of the screen on the left, the settings on the right](docs/img/remote.jpg)

## What is in here

| Folder | What it is |
|---|---|
| `panel-app` | The display, the remote with all settings, the window, the updates |
| `sensor-helper` | Reads the processor's temperature, with LibreHardwareMonitor |
| `frame-helper` | Reads frame rate and delay from Windows' own event tracing. It does not touch the game |
| `reset-helper` | Brings the USB screen back when its port was switched off |
| `setup` | The installer, its checks with a pretend Windows, and all licenses |

## Build it

Nothing to install, the compiler comes with Windows. Open Windows PowerShell in this folder. The first line allows scripts in this one window only, the second unpacks the flames to `panel-app\fire.loop`.

    Set-ExecutionPolicy -Scope Process Bypass
    Expand-Archive panel-app\fire.loop.zip panel-app
    .\panel-app\build.ps1
    .\setup\build-setup.ps1 -Loop panel-app\fire.loop

The checks:

    .\panel-app\PanelApp.exe --selftest
    .\setup\trial.ps1

`setup\trial.ps1` tries the installer against a pretend Windows. It installs nothing. For a few checks it starts harmless Windows programs (`ping`, `cmd`) in a temporary folder and removes that folder again.

## Updates

A build of your own does not look for updates, because it has no address and no key. Official ones ask the website once a day and take only files that are signed.

To estimate how many PCs use it, an official one also loads one tiny file from the release `counter` here, once a day for each Windows account. On the first day after an installation it is another file instead. GitHub counts how often they are loaded, and those totals are all we see. No name or number of the PC is sent. It can be switched off by itself under Settings, More, and with `Don't look` for new versions neither happens. The code is `Updater.Tell` in `panel-app\Updater.cs`.

## Who made it

Our team is called Five Minds: one person and four AIs. Joshua had the idea and directed the work. Claude (Anthropic), Codex (OpenAI), Antigravity (Google) and DeepSeek (DeepSeek) wrote and checked it. The companies did not take part and do not endorse it.

## Licenses

Fire Panel: see `LICENSE`. The flames are adapted from "Kaminfeuer" by Larvis, CC BY-SA 4.0. Everything else by others is listed in `setup\Credits and licenses.txt`. The source of the PawnIO modules inside LibreHardwareMonitorLib: `docs\PawnIO.Modules-0.2.2-source.zip`.
