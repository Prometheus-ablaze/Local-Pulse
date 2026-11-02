# Local Pulse
<!-- impeccable:product-schema 1 -->

## Platform
Native Windows desktop (C# / .NET 8 / WPF), with a system-tray icon and optional "Start with Windows". Migrated from the original Node + browser prototype.

## Users and purpose
Amlan wants a local PC optimizer that monitors memory, GPU and other device resources and suggests improvements. Confirmed priority: everyday speed and multitasking. No paid API budget.

## Constraints
Local processing, no cloud AI dependency. Suggestions explain measured evidence. No automatic system changes. Windows environment is established by the workspace. Temperature, hardware health and guaranteed speed gains are not established capabilities.

## Implementation assumptions
C# / .NET 8 WPF app. Telemetry is collected in-process via Windows performance counters, native memory queries, and WMI/CIM (hardware, drives, GPU). Live history is kept in RAM; explicit test sessions and settings persist locally under %LOCALAPPDATA%\LocalPulse. Runs as the invoking user with no administrator rights; elevated work is deferred to guided Windows UI. Framework and visual direction are implementation choices, not standing user preferences.
