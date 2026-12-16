# Computer use in LocDex

Open a project in Code mode and tell a tool-capable local model which open application to use. Try “Use computer_use to inspect Calculator and tell me which buttons you can see.”

**Allow for this task** asks once for the current request, even in Full access mode. It covers all open applications. A new request or a steering instruction requires fresh approval. The first dialog lets you include sensitive actions such as Send, Publish and Delete. With this box unchecked, LocDex blocks flagged actions without opening another prompt. Detection is incomplete. Only approve tasks you trust. Visible content, window titles and control values may be shared with the model. Accessible password fields are excluded from control inspection.

The model calls `list_windows`, then `get_window_state` with a returned ID. It can invoke a button, replace a field, toggle, select, expand, collapse or scroll when the control supports that operation. Screenshots of the same window preserve inspected control IDs. LocDex rechecks the target before acting. Input, a new inspection, a different window or listing windows again expires the previous controls. Inspect again to verify the result. Longer desktop tasks can continue with desktop-only calls up to 16 total tool calls in the reply.

After the first approval, a violet and teal glow marks the screen edges and surrounds a separate LocDex pointer at action targets. Reading and thinking can leave the pointer still. **Press Esc to cancel** even while the model is thinking. Cancellation cannot undo an action already sent. If Windows cannot reserve Escape, LocDex stops before accessing the desktop.

For a vision model, try “Use computer_use to take a screenshot of the open Calculator window and read the display.” Windows Graphics Capture sends the selected window image to the selected local model in this turn. A screenshot includes everything visible inside the window, including private text. The image isn't saved as a chat attachment.

LocDex uses accessibility controls and targeted window messages for mouse operations. It does not reposition the Windows cursor. Some applications ignore these messages. Coordinate actions require a foreground window and an unobstructed target. Keyboard input still uses Windows focus and SendInput. Avoid typing into the target during an action.

Requires Windows 10 build 19041 or later, .NET 10 Desktop and a supported graphics device for screenshots. Works with already-open windows. Elevated, protected and minimized windows may be inaccessible. No ChatGPT installation is needed.

## Isolated Windows check

The test executable launches its own WPF fixture and limits discovery to that process. It uses a test approval callback. Leave the mouse and keyboard idle during the check. The optional last command uses the currently loaded vision model for a screenshot reading and a button invocation.

```powershell
dotnet restore
dotnet build -c Release --no-restore -p:OutputPath=bin/computer-check/ -p:DefineConstants=COMPUTER_TEST -p:StartupObject=LocDex.ComputerCheck --nologo
dotnet bin/computer-check/LocDex.dll
dotnet bin/computer-check/LocDex.dll --live
```
