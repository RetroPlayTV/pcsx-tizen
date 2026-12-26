# Provenance and license

- `vendor/pcsx_rearmed`: https://github.com/libretro/pcsx_rearmed at
  `69dbebafa1bd71e873a054c1751636907044f0fe` (upstream reference).
  License GPL-2.0 (see `vendor/pcsx_rearmed/COPYING`, `AUTHORS`). Included dependency
  `frontend/libpicofe` at `a2697389e76744cfa0c56c13a172845c45ede719`
  (notaz/libpicofe; license notes in its README). Bundled deps under
  `vendor/pcsx_rearmed/deps/` carry their own licenses: lightrec
  LGPL-2.1-or-later, GNU lightning LGPL-3.0-or-later (COPYING.LESSER), libchdr
  BSD-3-Clause, libretro-common MIT-style. Note: lightrec+lightning are only
  linked when DYNAREC=lightrec (host x86_64 default). The Tizen ARM
  configuration uses DYNAREC=ari64, so lightning (LGPLv3+, a known tension
  with GPL-2.0-only) is not in the ARM binary. Re-check before distribution.
- Files outside `vendor/` (CMake, scripts, Tizen skeleton, docs) are new.
  Because the app links the GPL core, the distributed TPK is a combined work
  and must be distributed under GPL-2.0 terms (source offer, same license).
  Suggested license for our files: GPL-2.0-or-later.
- No BIOS, firmware, disc images or other console/game data are included or
  downloaded. The TV host uses HLE BIOS emulation. Users supply their own lawful game images.
- bondesio/tizpsx was read for reference (Tizen toolchain path, softfp
  platform choice, manifest shape). No code was copied from it.
