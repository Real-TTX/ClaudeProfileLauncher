# Desktop Profiles

Ein Windows-Launcher für mehrere Konten in derselben Desktop-App. Wähle eine App, dann ein Konto wie „Arbeit“ oder „Privat“ und klicke auf **Starten**. Jedes angelegte Konto erhält einen eigenen lokalen Profilordner. Die Anmeldung findet in der Original-App statt.

![App- und Kontoauswahl in Desktop Profiles](https://raw.githubusercontent.com/Real-TTX/DesktopProfiles/main/docs/launcher.png)

## Installieren

1. Lade **DesktopProfiles-Windows.zip** aus dem [aktuellen GitHub-Release](https://github.com/Real-TTX/DesktopProfiles/releases/latest) herunter und entpacke es.
2. Öffne **Installieren.cmd**. Danach findest du **Desktop Profiles** im Windows-Startmenü. Die Installation gilt für deinen Windows-Benutzer.
3. Für die portable Verwendung kannst du **DesktopProfiles.exe** direkt aus dem entpackten Ordner starten.

## Ein Konto starten

1. Wähle die installierte App in der Liste. Mit **Standardkonto** öffnest du ihr bisheriges Standardprofil.
2. Wähle **Konto hinzufügen…** und vergib einen Namen. **Konto anlegen** wählt das neue Konto aus.
3. Klicke auf **Starten**. Warte bei der ersten Anmeldung, bis der Launcher das gewählte Profil bestätigt hat. Melde dich anschließend im zugehörigen App-Fenster an.
4. Bei späteren Starts genügt ein Doppelklick auf das Konto. Mit **Umbenennen…** kannst du seinen Anzeigenamen jederzeit ändern.

| App | Hinweise |
| --- | --- |
| Claude Desktop | Unterstützt das offizielle Windows-Paket (MSIX). Konten aus dem bisherigen Starter **Claude-Konten** erscheinen automatisch. |
| Microsoft Edge und Google Chrome | Jedes Konto verwendet einen eigenen Browser-Datenordner. Eine feste Unternehmensrichtlinie für den Datenordner kann die Auswahl sperren. |
| Visual Studio Code | Jedes zusätzliche Konto bekommt eigene Benutzerdaten und einen eigenen Erweiterungsordner. |
| Weitere Chromium- oder Electron-Apps | Über **App hinzufügen…** die Haupt-EXE auswählen. Die App muss `--user-data-dir` für eigene Profile unterstützen. Der Launcher prüft beim Start den Profilpfad eines Renderers der betreffenden App. |

Bei Claude kann die Browseranmeldung einen Link an das Standardfenster zurückgeben. Wähle im Browser **Mit Code anmelden**, falls angeboten, und trage den Code in dem Claude-Fenster ein, das du über den Launcher geöffnet hast. [Claude-Anmeldehilfe](https://support.claude.com/en/articles/13189465-log-in-to-your-claude-account)

Die Profile trennen die Daten, die eine App in ihrem Profilordner verwaltet. Windows-Anmeldeinformationen, betriebssystemweite Dienste, externe Werkzeuge und Projektdateien können von mehreren Profilen gemeinsam verwendet werden. Wie eine App Anmeldungen speichert und wie lange eine Sitzung gültig bleibt, entscheidet die App. [Chromium-Profilordner](https://chromium.googlesource.com/chromium/src/+/main/docs/user_data_dir.md) · [Edge-Richtlinie](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-policies/userdatadir) · [VS-Code-Startoptionen](https://code.visualstudio.com/docs/configure/command-line)

## Updates und lokale Daten

**Updates** im Launcher öffnet das aktuelle GitHub-Release. Schließe den Launcher und führe **Installieren.cmd** aus dem neu entpackten Paket aus. Die Ziel-Apps behalten ihren jeweiligen Updatekanal. Hat ein Update die EXE einer selbst hinzugefügten App verschoben, kannst du sie beim nächsten Start neu auswählen. Ihre Kontoordner bleiben dabei zugeordnet.

| Daten | Speicherort |
| --- | --- |
| Installierter Launcher | `%LOCALAPPDATA%\Programs\DesktopProfiles` |
| Eigene App-Einträge | `%LOCALAPPDATA%\DesktopProfiles\Apps` |
| Kontonamen und zusätzliche Profile pro App | `%LOCALAPPDATA%\DesktopProfiles\Daten\<App-ID>\` |
| Claude-Konten, auch aus dem bisherigen Starter | `%LOCALAPPDATA%\ClaudeKonten\` |

Für das Standardkonto verwendet die jeweilige App ihren regulären Speicherort.

## Entwickeln

Die folgenden Befehle bauen und prüfen den Quellcode unter Windows mit dem C#-Compiler des .NET Framework 4.x.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Build.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\Run.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Paketieren.ps1
```

Der Build erstellt `DesktopProfiles.exe`. Das geprüfte Release-Paket liegt in `dist\DesktopProfiles-Windows.zip`. GitHub Actions baut und testet Änderungen unter Windows. Ein gepushter Versionstag wie `v1.0.0` veröffentlicht das zugehörige ZIP als Release.
