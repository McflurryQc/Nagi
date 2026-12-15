# Manifests

- `theme-installer.yaml`, `core-installer.yaml`: Playnite installer manifests,
  served from `main` through raw GitHub URLs. `tools/release.ps1` adds a package
  entry to each one per release. Don't edit published entries.
- `addons/`: add-on manifests to submit to
  [PlayniteAddonDatabase](https://github.com/JosefNemec/PlayniteAddonDatabase),
  in the same folder layout. They are submitted once; updates only touch the
  installer manifests.

Check them with Toolbox (the installer manifests need at least one release):

```powershell
& "$env:LOCALAPPDATA\Playnite\Toolbox.exe" verify installer manifests\theme-installer.yaml
& "$env:LOCALAPPDATA\Playnite\Toolbox.exe" verify addon manifests\addons\themes_fullscreen\McflurryQc_Nagi.yaml
```
