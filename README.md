# Fire Panel

Your PC's numbers over moving flames, on a 3.5 inch USB screen (Turing / TURZX, 1A86:5722), in a window or on any monitor. For Windows 10 and 11, 64-bit. Free, no account, no ads, no tracking.

It is a beta: so far it has run on one real PC, plus simulated ones in its automatic checks.

## What is in here

| Folder | What it is |
|---|---|
| `panel-app` | The display, the remote with all settings, the window, the updates |
| `sensor-helper` | Reads the processor's temperature, with LibreHardwareMonitor |
| `frame-helper` | Reads frame rate and delay from Windows' own event tracing. It does not touch the game |
| `reset-helper` | Brings the USB screen back when its port was switched off |
| `setup` | The installer, its checks with a pretend Windows, and all licenses |

## Build it

Nothing to install, the compiler comes with Windows. Unpack `panel-app\fire.loop.zip` in its folder first, these are the flames.

    panel-app\build.ps1
    setup\build-setup.ps1 -Loop panel-app\fire.loop

The checks:

    panel-app\PanelApp.exe --selftest
    setup\trial.ps1

`setup\trial.ps1` tries the installer against a pretend Windows and changes nothing.

## Updates

A build of your own does not look for updates, because it has no address and no key. Official ones ask the website once a day and take only files that are signed.

## Who made it

Joshua had the idea and directed the work. Claude (Anthropic), Codex (OpenAI) and Antigravity (Google) wrote and checked it. The companies did not take part and do not endorse it.

## Licenses

Fire Panel: see `LICENSE`. The flames are adapted from "Kaminfeuer" by Larvis, CC BY-SA 4.0. Everything else by others is listed in `setup\Credits and licenses.txt`.