# ![PCSX TV — PlayStation emulator for Samsung Smart TVs](docs/assets/pcsx-tv.png)

PCSX TV is a free PlayStation emulator for Samsung Smart TVs running Tizen. It uses a C# interface built with Tizen NUI and the PCSX ReARMed libretro core. The project has no ads or subscriptions.

**Development snapshot · 5.0.2**  
The target test device is the Samsung QN90B. This repository contains source code for development and testing. We plan to submit the USB edition to Samsung for review.

## Playing from USB

Connect a USB drive with your own legally obtained disc images. For a BIN/CUE game, keep the files together and preserve the track names referenced by the CUE file. An optional image with the same base name supplies local cover art.

```text
PS1/
  My Game.cue
  My Game.bin
  My Game.jpg
```

The app uses HLE BIOS emulation. No commercial games, proprietary BIOS files or signing certificates are included. The interface supports English, Portuguese and Spanish.

## Store plans

The development host supports both USB and network game libraries. The planned store edition will load games from USB. The optional [LAN server](docs/NETWORK_ROM.md) caches artwork on the host and serves covers as you browse. ScreenScraper support runs on the host and requires your own developer credentials.

## Development

- [TV host](tizen/dotnet-host/) and [tests](tests/PcsxTizenTv.Tests/)
- [PCSX ReARMed source](vendor/pcsx_rearmed/) and [third-party notices](NOTICE.md)
- [Guia em português e verificações](LEIA-ME-V5.md)

Use the .NET 8 SDK for the host checks. Run the static checks with Python 3 and Pygments before generating build output.

```sh
python3 tizen/tests/check_project.py
dotnet test tests/PcsxTizenTv.Tests -c Release
dotnet run --project tizen/tests/PortableTests.csproj -c Release
dotnet build tizen/dotnet-host -c Release
```

For the native core tests on Linux, install CMake, make, rsync and a C compiler.

```sh
cmake -S . -B _build/host
cmake --build _build/host
ctest --test-dir _build/host --output-on-failure
```

See [the Tizen build script](scripts/docker-tizen.sh) for the ARM build and packaging workflow. Installing on a TV requires your own signing credentials.
