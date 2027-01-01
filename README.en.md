# PeriPulse

[Русская версия](README.md) · [MIT License](LICENSE)

PeriPulse is a lightweight Windows 11 tray application for monitoring the battery level of selected wireless peripherals. It was built to make battery status available without keeping vendor utilities open.

## Supported devices

| Device | Connection | Battery reading |
| --- | --- | --- |
| Attack Shark R5 Ultra | 2.4 GHz USB receiver (373E:0047) | Measured value; polls at intervals of at least 60 seconds |
| Logitech G435 SE | LIGHTSPEED USB receiver (046D:0ACB, USB revision 0009) | Estimated from voltage, shown with ≈; manual by default |

Hardware support is model- and revision-specific. Unsupported devices and failed measurements are not reported as a fabricated battery percentage. The AJAZZ AK832 is documented as research, not currently supported.

## Features

- System-tray icon and compact device cards with the last measured battery levels.
- Manual refresh, optional automatic polling, and low-battery warnings for the mouse.
- Local monitoring without an account or cloud service.
- Preview mode using simulated sources, for development without sending hardware requests.

The G435 SE battery request may briefly interrupt audio or microphone operation. Optional automatic headset polling runs at intervals of at least 15 minutes.

## Build and run

Requirements: Windows 11 and the .NET 10 SDK with Windows Desktop Runtime.

```powershell
dotnet run --project src/PeriPulse.Desktop -c Release
```

Close any vendor web-driver tab before starting PeriPulse to avoid concurrent access to the receiver. Select **Exit** from the tray menu to stop the application and polling.

For a non-hardware preview:

```powershell
dotnet run --project src/PeriPulse.Desktop -c Release -- --preview
```

## Tests

```powershell
dotnet build src/PeriPulse.Desktop -c Release -warnaserror
dotnet test tests/PeriPulse.Tests -c Release -warnaserror
```

The automated tests cover battery providers, the HID protocol, state handling, polling intervals, device cards, and tray placement without requiring connected hardware.

## Contributing

Bug reports and improvements are welcome. When reporting a hardware issue, include the model, receiver VID/PID, Windows version and observed behavior, but remove serial numbers, private paths and other personal information. Do not send unverified HID write or configuration commands.

- [Architecture](docs/ARCHITECTURE.md)
- [Device protocols and hardware verification](docs/DEVICE_PROTOCOLS.md)
- [Roadmap](docs/ROADMAP.md)

## License

PeriPulse is distributed under the [MIT License](LICENSE). The G435 voltage curve includes material from another MIT-licensed project; see [third-party notices](docs/THIRD_PARTY_NOTICES.md).

PeriPulse is an independent project and is not affiliated with or endorsed by the peripheral manufacturers.
