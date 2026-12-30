# Netcube Term

![Netcube Term](branding/logo-siyah.png)

A small tabbed connection manager for Windows. Sessions live in folders and everything is encrypted with a master password.

**[Download the latest version](https://github.com/eesen77/netcube-terminal/releases/latest)**: extract the zip and run `NetcubeTerm.exe`; there is nothing to install. The exe is not code signed yet, so Windows SmartScreen may show a warning.

*[Türkçe README](README.md)*

> **NetCube Intent now lives here.** The change planning and configuration audit tool, formerly [a separate project](https://github.com/eesen77/netcube-intent), has been part of Netcube Term since version 1.3 (Tools > Change planning and audit) and is developed only here.

[User guide (PDF, in Turkish)](docs/NetcubeTerm-Kullanim-Kilavuzu.pdf)

## Features

- **Session types:** SSH, SFTP, SCP, Telnet, raw TCP, serial port, RDP and VNC (in tabs), local shell (PowerShell, cmd, WSL), web browser
- **Configuration backup:** fetches the configuration of selected switches, routers and firewalls over SSH or Telnet, on request or daily, stores it encrypted, adds a version only when something changed and shows the differences in colour (Cisco, Aruba, Huawei, Comware, FortiGate, Juniper, MikroTik or your own command)
- **Configuration audit:** examines a stored backup without connecting to the device; gives a security score, prioritised findings and fix commands (Cisco IOS and IOS-XE, Aruba CX, ProCurve / ArubaOS-Switch, Huawei VRP)
- **Change planning:** describe the change in plain words and get commands, verification, rollback, diff and a risk assessment per device, for routing/VXLAN, 802.1X, cabling, hardening, campus and WAN/VPN. Older models such as Catalyst 2960-X/XR, Catalyst 1000 and ProCurve 2530–5400R are included. **It never sends anything to a device**; the output is a draft, so verify it for your model and version
- **Implementation guide:** turns the plan into one document (HTML) with a preparation list, the values to fill in, the explanation and commands of each step, verification and rollback. You hand it to the person responsible for the network, who applies the commands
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
- Plans and audits are stored encrypted, and the planning page has no network access. Files exported from it are not encrypted.
- TFTP, FTP, Telnet, raw TCP and VNC are not encrypted; use them only on trusted networks or through a jump host.

## Code signing policy

**Status:** releases are not code signed yet. An application for the free signing that SignPath Foundation offers to open source projects is being prepared. Once it is approved, this applies:

> Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org)

- **Committers and reviewers:** [eesen77](https://github.com/eesen77). Every outside contribution is reviewed before it is merged
- **Approvers:** [eesen77](https://github.com/eesen77). Each release is approved by hand
- **Build:** only files built from the source in this repository on [GitHub Actions](https://github.com/eesen77/netcube-terminal/actions) are signed

**Privacy policy:** this program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. It only opens the connections you start or schedule. The check for updates is off by default; when you turn it on or start it by hand, GitHub is asked for the latest release ([GitHub privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)). The terminal is displayed by the Microsoft Edge WebView2 component of Windows, which may send diagnostic data to Microsoft depending on your Windows settings ([Microsoft privacy statement](https://privacy.microsoft.com/privacystatement)).

**Uninstalling:** delete `NetcubeTerm.exe` and the folder `%LOCALAPPDATA%\NetcubeTerm`, which holds temporary files. To remove the saved sessions too, delete the folder `%APPDATA%\NetcubeTerm`; this cannot be undone.

## Development

```powershell
dotnet test          # builds and runs the tests
.\publish.ps1        # builds the zip with the single exe in dist\
```

Texts in the source are Turkish; their English versions are in `Assets\en.txt`.

## Licence

[MIT](LICENSE) © 2026 NetCube. Licences of the components: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)
