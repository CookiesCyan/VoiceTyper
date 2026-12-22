# Voice Typer

Voice typing for any Windows app. Press Ctrl+Alt+V, talk, and the text is typed where your cursor is.
Speech is turned into text on your PC with Whisper, so it's free and needs no account.

**Download:** get `VoiceTyperSetup.exe` from the [latest release](https://github.com/CookiesCyan/VoiceTyper/releases/latest) and open it.
It installs for your user only, needs no admin rights and keeps itself up to date.
Uninstall it from Windows settings, under Apps.

`VoiceTyper.exe` is the same app without installing.

## Releasing a new version

Raise `<Version>` in `VoiceTyper.csproj` and push to `main`. GitHub builds the exe and publishes it.
Installed copies pick it up within a few hours.
