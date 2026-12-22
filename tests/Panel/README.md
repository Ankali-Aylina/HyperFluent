# Control center panel tests

Isolated regression checks for tray panel placement and device session decisions. The project links the product sources directly; it does not copy `MainWindow`, start WinUI, read WMI, touch the registry, or use ADB.

Run from the repository root:

```powershell
dotnet run --project tests/Panel -c Release
```

Coverage:

- `desktop/TrayPanelPlacement.cs`: primary display at 100%, 150% and 200% on all four edges, a secondary display left of the primary with absolute `WorkArea` coordinates (the `1e58a93` fix), 72 px appbars on each edge, autohide, small work areas and negative origins.
- `desktop/PadConnection.cs`: the `Warning` decision for monitor count and driver issues. `ReadAsync` is not called, so the WMI and registry branches are not exercised.
- `desktop/DeviceEntry.cs` and `desktop/CollaborationAction.cs`: offline pinned devices, pad mirror/extend/keyboard share sessions, pending cancellation, smart desktop, hotspot capability and ambiguous target selection.
- `desktop/TransferUpdate.cs` and `desktop/FileArt.cs`: incoming metadata, progress, terminal states, latest row file size and task identity changes.

Not covered here: real window sizing, DPI awareness, tray clicks, rendered layout and the interactive WinUI surface. Those require the separate WinUI acceptance run.
