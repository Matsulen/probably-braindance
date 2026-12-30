# Braindance Expansion

Source snapshot for version 1.0.11-b of the Braindance Expansion mod for Probably Stolen. The Windows game assemblies and artwork are not redistributed in this repository. The playable download is available on [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3858690947).

## Build

Use PowerShell 7 and the .NET 10 SDK. For the complete package and art tests, restore the matching release's `mod/Textures/` tree locally from your Workshop installation, and supply the Workshop preview as `release/preview.png`. Point the build at the game's own Managed directory:

```powershell
& "./tools/Build-Verified.ps1" -GameManagedDir "<Game directory>/Probably Stolen_Data/Managed"
```

The build does not install the mod or publish to Steam. Keep local assembly copies, restored art, and generated packages out of source control.

## Contributing translations

See the [community translation guide](translations/community/README.md) for submission paths and copyable prompts in Chinese and English.

Spanish translation: FastWey. Polish translation: DragoV13.

## License

The project source in this repository is provided under [MITNC-1.0 (MIT + NO CLAUDE)](LICENSE). The base game and assets not included here are not licensed by this repository.
