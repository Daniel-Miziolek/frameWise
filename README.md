# FrameWise

A Windows app that detects the game you are playing, checks whether it runs as fast as it should on your PC, and helps you fix it when it doesn't.

## Features

- Detects running and installed games
- Shows FPS, 1% low, temperatures and CPU, GPU, RAM and VRAM usage
- Reads the graphics settings of supported games
- Estimates the expected FPS and points to the likely cause when the game runs slower
- Applies fixes with one click, and most of them can be undone
- Optional AI assistant (Claude) that suggests and applies fixes, asking for approval by default

## Getting started

Requires Windows 10/11 x64 and the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```powershell
dotnet run --project src/FrameWise -c Release
```

FPS measurement may require running the app as administrator. CPU temperature also needs the [PawnIO](https://pawnio.eu/) driver.

The AI assistant needs a Claude API key, which you can add in the app under **AI assistant → Settings**. API usage is paid. Your hardware list, measurements, game settings and the names of background programs are sent to Claude.

## Status

Early version. FPS estimates are approximate, not benchmarks.

## Built with

C#, .NET 9, WPF, WebView2, LibreHardwareMonitor and the Claude API.
