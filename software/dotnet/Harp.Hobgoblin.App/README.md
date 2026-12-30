# Harp Hobgoblin dashboard

Run from the repository root with the .NET 8 SDK.

```sh
dotnet run --project software/dotnet/Harp.Hobgoblin.App
```

Open the printed localhost URL in desktop Chrome or Edge. Select **Connect**, then choose the Hobgoblin USB serial port. The app checks the device identity and switches it to Active mode.

The browser session uses the generated `Harp.Hobgoblin` bindings for all device payloads and Web Serial for transport. The transport originated in [Harp Toolkit Web](https://github.com/harp-tech/toolkit-web).

The documentation build publishes the app under `/app/` using `docs/publish-app.ps1`. The published site requires HTTPS or localhost for Web Serial.
