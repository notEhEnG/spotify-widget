# Primary sources checked 15 November 2026

- [Windows media session manager](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssessionmanager?view=winrt-26100): list current media sessions and receive session changes.
- [Windows media session](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssession?view=winrt-26100): playback properties, timeline events and transport commands.
- [WinRT APIs in desktop .NET apps](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/winrt-apis-desktop-apps): Windows-targeted TFM configuration.
- [Spotify current track endpoint](https://developer.spotify.com/documentation/web-api/reference/get-the-users-currently-playing-track): documented track/album metadata; no lyrics field in its response schema. This app does not call Spotify's Web API.
- [LRCLIB API documentation](https://lrclib.net/docs): exact metadata lookup, synchronized/plain lyrics, duration matching, client identification and rate-limit backoff.
- [Game Bar widget overview](https://learn.microsoft.com/en-us/xbox/game-bar/overview): Game Bar widgets use UWP XAML; this chosen desktop app is a different integration.
- [Microsoft .NET Windows installation guidance](https://learn.microsoft.com/en-us/dotnet/core/install/windows): SDK/runtime distinction and isolated installation support.
- [Official .NET 10 release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json): local SDK download and SHA-512 verification evidence is in `.tools/sdk-source.json`.
- [DWM backdrop types](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type): transient-window material is Desktop Acrylic on supported Windows 11 builds, minimum build 22621.
- [Extending the DWM frame](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmextendframeintoclientarea): negative margins extend glass across the client area.
