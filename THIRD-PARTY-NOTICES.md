# Third-party components

- RootEncoder 2.8.1 — Pedro Sánchez — Apache-2.0. https://github.com/pedroSG94/RootEncoder
- F2 detail-request signer and client configuration — Johnserf-Seed — Apache-2.0, commit 62f01b95c1afb772d8cde5a4235c700b016155e8. Java port reused from the user's existing Douyin probe project; namespace and desktop manifest adapter added. https://github.com/Johnserf-Seed/f2
- MediaMTX 1.21.3 — bluenviron — MIT. https://github.com/bluenviron/mediamtx
- FFmpeg / ffprobe 8.1.1 essentials Windows build — FFmpeg contributors / Gyan Doshi — GPL-3.0. Separate executables used for recording metadata and remuxing. Build: https://www.gyan.dev/ffmpeg/builds/ ; source commit: https://github.com/FFmpeg/FFmpeg/commit/239f2c733d . License and original build configuration are in `licenses/FFmpeg-GPL-3.0.txt` and `licenses/FFmpeg-build-info.txt`.
- ZXing Android Embedded 4.3.0 — JourneyApps — Apache-2.0. https://github.com/journeyapps/zxing-android-embedded
- ZXing — Apache-2.0. https://github.com/zxing/zxing
- QRCoder 1.6.0 — MIT. https://github.com/codebude/QRCoder
- Microsoft WebView2 SDK — Microsoft WebView2 SDK license. https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.2903.40
- .NET 10 runtime — Microsoft, .NET contributors — MIT and bundled third-party notices. https://github.com/dotnet/runtime

License texts are included in the packaged `licenses` directory. The .NET runtime also includes its own notices. Debug APKs use a development signing key and are intended for local testing.
