# Ícone launcher (`pcsxtizen.png`)

Ícone **512×512** + variante **117×117** para `tizen-manifest.xml` (nome **PCSX TV** no launcher).

Regenerar:

```bash
python3 scripts/generate-app-icon.py
```

- `retrotizen-manifest-source.jpg` / `retrotizen-icon-source.png` — logo oficial do manifest (512×512 no launcher).
- Se a source não existir, gera ícone vectorial procedural com a paleta PCSX TV.

- `retrotizen-shell-bg.png` — wallpaper shell PCSX TV (boot, loading, biblioteca e menus).
- `library-hero-bg.jpg` — fallback se o PNG shell não existir no pacote.
- Não colocar BIOS, firmware ou disc images aqui.