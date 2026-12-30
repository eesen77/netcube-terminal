# Netcube Term

![Netcube Term](branding/logo-siyah.png)

A small tabbed connection manager for Windows. Sessions live in folders and everything is encrypted with a master password.

**[Download the latest version](https://github.com/eesen77/netcube-terminal/releases/latest)**: extract the zip and run `NetcubeTerm.exe`; there is nothing to install. The exe is not code signed yet, so Windows SmartScreen may show a warning.

*[Türkçe README](README.md)*

## Features

- **Session types:** SSH, SFTP, SCP, Telnet, raw TCP, serial port, RDP and VNC (in tabs), local shell (PowerShell, cmd, WSL), web browser
- **Configuration backup:** fetches the configuration of selected switches, routers and firewalls over SSH or Telnet, on request or daily, stores it encrypted, adds a version only when something changed and shows the differences in colour (Cisco, Aruba, Huawei, Comware, FortiGate, Juniper, MikroTik or your own command)
- **Inheritance from folders:** user name, password, enable password, domain and jump host are entered once on the folder
- **Jump hosts, SSH tunnels** (local, remote, SOCKS) and **SSH agent** (Windows OpenSSH, Pageant)
- **Automatic lock** when idle, with Windows, or with Ctrl+Shift+L; connections keep running
- **Automatic reconnect** and the tabs of the last run
- **Commands and macros:** saved commands with fields such as `interface {port}`, macro recording, ready-made packs for Cisco, Aruba CX, Huawei, Comware, FortiGate and Linux
- **MultiExec** and split screen
- **Output:** coloured states and addresses, regex search, encrypted session logs, save the whole terminal text or write a live `.log` file (these two are not encrypted)
- **Tools:** network and port scanner, open ports, TFTP and FTP server, text editor
- **Import** from MobaXterm and mRemoteNG; encrypted backup and restore
- **Languages:** English and Turkish, chosen from the theme menu; themes from light to black

## Requirements

Windows 10 1809+ / 11 (x64) and the Edge WebView2 Runtime (part of Windows 11).

## Data and security

- Data is in `%APPDATA%\NetcubeTerm`. For portable use, create a folder named `data` beside the exe.
- The vault is encrypted with AES-256-GCM; its key is protected by the master password through Argon2id. **A forgotten master password cannot be recovered.**
- While the application is open, data is decrypted in memory. The automatic lock protects the screen only.
- Configuration backups send reading commands only, and stop after the same login is refused three times.
- The check for updates is off by default and sends no personal data to GitHub.
- TFTP, FTP, Telnet, raw TCP and VNC are not encrypted; use them only on trusted networks or through a jump host.

## Development

```powershell
dotnet test          # builds and runs the tests
.\publish.ps1        # builds the zip with the single exe in dist\
```

Texts in the source are Turkish; their English versions are in `Assets\en.txt`.

## Licence

[MIT](LICENSE) © 2026 NetCube. Licences of the components: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)
