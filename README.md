# eFur Desktop

Unofficial Windows client for eFur. This release is independent of the official eFur app.

## License

The original eFur Desktop client code is licensed under MIT. Third-party assets and dependencies are distributed under their own terms. See the third-party material and license notices.

## Third-party material

- Android backgrounds and translations come from the eFur project and are used with permission from Lexy. Translation project: https://github.com/eFurry/android-translation.
- The original eFur paw icon is used with permission from Lexy.
- Google Material Icons are distributed under Apache License 2.0.
- Roboto and Mulish are accompanied by their respective license texts.
- The Discord and Telegram community-link icons use paths from Simple Icons. The marks identify their respective services.
- The Windows build includes Magick.NET and the .NET desktop runtime. See the license and notice files in the distribution.

## Build on Windows

Use the .NET 9 SDK and run from the source folder:

```powershell
dotnet publish .\src\Efur.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\publish
```

Run eFur Desktop.exe from the publish folder. Video compression and conversion require an FFmpeg Windows executable beside the app or on PATH.
