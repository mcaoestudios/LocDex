# Contributing to LocDex

LocDex is a Windows desktop app built with WPF. Open [LocDex.csproj](../LocDex.csproj) from the repository root. The project includes C# and XAML files from subfolders.

## Where to work

| Area | Folders under [src](../src) |
| --- | --- |
| Shell, menus, tabs and conversation views | [UI](../src/UI), [Chat](../src/Chat), [Settings](../src/Settings) |
| Basalt and Strata discovery, startup and inference | [AI](../src/AI) |
| Project folders, source control and access decisions | [Projects](../src/Projects), [Git](../src/Git), [Permissions](../src/Permissions) |
| Imported conversations and local recall | [History](../src/History), [Migration](../src/Migration), [Memory](../src/Memory) |
| Speech, research and desktop interaction | [Voice](../src/Voice), [Research](../src/Research), [ComputerUse](../src/ComputerUse) |
| System readings and release checks | [Monitoring](../src/Monitoring), [Updates](../src/Updates) |

The two inference engines share a client and startup controls. Keep shared changes in [AI](../src/AI). Put checks in [tests](../tests), runtime assets in [Assets](../Assets) and user guides in [docs](../docs).

## Run the checks

On Windows x64 with the .NET 10 SDK, run these commands from the repository root.

```powershell
dotnet build -c Release -o bin/check
dotnet bin/check/LocDex.dll --check
```

For Git changes, use a separate test build with Git for Windows installed. This check uses temporary repositories and simulated GitHub requests.

```powershell
dotnet build -c Release -p:DefineConstants=FLOW_TEST -o bin/git-check
dotnet bin/git-check/LocDex.dll --git-check
```

Follow the [release build instructions](../docs/ARCHITECTURE.md#build-from-source) for installer changes. Keep private conversations, local settings, credentials and generated installers out of commits. Use synthetic data in examples and screenshots.
