#!/bin/sh
# Gera disco + jewel case em /tmp e valida PNGs (ImageSharp, net8).
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
WORK="${PCSXTIZEN_COVER_WORK:-$ROOT/_build/cover-smoke-work}"
mkdir -p "$WORK"

cat >"$WORK/CoverRasterSmoke.csproj" <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <RootNamespace>CoverSmoke</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="SixLabors.ImageSharp" Version="2.1.10" />
  </ItemGroup>
  <ItemGroup>
    <Compile Include="/work/tizen/dotnet-host/CoverArtRaster.cs" Link="CoverArtRaster.cs" />
    <Compile Include="/work/tests/PcsxTizenTv.Tests/Shims/HostDiag.cs" Link="HostDiag.cs" />
  </ItemGroup>
</Project>
EOF

cat >"$WORK/Program.cs" <<'EOF'
using System;
using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using PcsxTizenTv;

var outDir = "/work/_build/cover-smoke-out";
Directory.CreateDirectory(outDir);
var stem = Path.Combine(outDir, "game-test");
var disc = stem + "-disc.png";
var preview = stem + "-preview.png";
var jewel = stem + "-jewel.png";

CoverArtRaster.WritePlaceholderDisc(disc);
if (!File.Exists(disc) || new FileInfo(disc).Length < 256)
{
    Console.Error.WriteLine("FAIL placeholder disc");
    Environment.Exit(1);
}

CoverArtRaster.WriteVariants(stem, File.ReadAllBytes(disc));
preview = stem + "-preview.png";
CoverArtRaster.WriteDiscFromFile(preview, disc);
CoverArtRaster.WriteJewelCase(jewel, preview, null);

foreach (var f in new[] { disc, preview, jewel })
{
    var len = new FileInfo(f).Length;
    if (len < 256)
    {
        Console.Error.WriteLine($"FAIL too small: {f} ({len})");
        Environment.Exit(1);
    }
    using var im = SixLabors.ImageSharp.Image.Load(f);
    Console.WriteLine($"OK {Path.GetFileName(f)} {im.Width}x{im.Height} {len} bytes");
}

Console.WriteLine("cover-raster-smoke PASS");
EOF

docker run --rm -v "$ROOT:/work" -v "$WORK:$WORK" -w "$WORK" mcr.microsoft.com/dotnet/sdk:8.0 \
  sh -c "dotnet run -c Release --project $WORK/CoverRasterSmoke.csproj" || {
  echo "docker dotnet failed; trying host dotnet..." >&2
  (cd "$WORK" && dotnet run -c Release)
}
