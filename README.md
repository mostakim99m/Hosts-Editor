# Hosts Editor

Edit the Windows hosts file safely — turn entries on and off, spot conflicts, with automatic backups.

<p align="center"><img src="docs/screenshot.png" alt="Hosts Editor" width="720"></p>

## Features

- Every host in a clear list, grouped by where it points: Blocked (0.0.0.0), This PC (127.0.0.1, ::1) and each other address; search by name, address or note, or edit the plain text.
- Add, edit, delete, or turn an entry off (it becomes a comment) — with undo.
- Names sent to two addresses are marked "Not used", because Windows only uses the first.
- Typing checks: addresses and names are validated, with a hint when someone tries wildcards or ports.
- Nothing changes until **Save**; untouched lines, comments and spacing are written back exactly as they were.
- Before each save the current file is backed up (newest 30 kept); any backup can be loaded back.
- Notices when another program changed the file, clears the DNS cache after saving, light and dark theme.

## Download

Get the latest version from **[Releases](https://github.com/mostakim99m/Hosts-Editor/releases/latest)**:

| File | Description |
|---|---|
| `HostsEditor-Setup-x.y.z.exe` | Installer |
| `HostsEditor-Portable-x.y.z.zip` | Portable — unzip and run `HostsEditor.exe` |

Requires Windows 10 or 11 and administrator rights (Windows only lets administrators save the hosts file).

> Windows SmartScreen may warn on first run because the app is not code-signed: choose **More info › Run anyway**.
> Antivirus software may block changes to the hosts file; the app shows the error — allow Hosts Editor there.

## Good to know

- The hosts file has no wildcards or ports: `*.example.com` or `example.com:8080` do not work.
- Browsers that use their own secure DNS may keep old results until they are restarted.
- To edit another file instead of the system one: `HostsEditor.exe "D:\test\hosts"`.

## Building

Run **Actions › Build Windows › Run workflow** (version from the `VERSION` file). To build locally, run `build.bat` — it uses the C# compiler built into Windows.

You can also upload a `.zip` of the updated source to the repo root (**Add file › Upload files**): it is unpacked into the repo, built and released automatically. Bump the version first.

---

Developed by **Mostakim Alam**
