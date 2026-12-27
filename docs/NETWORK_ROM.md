# Biblioteca em rede

Use Python 3.10 ou superior e instale Pillow para gerar as capas. Na raiz do projeto, inicie o servidor com uma pasta dedicada aos jogos.

```bash
env -u PYTHONHOME -u PYTHONPATH python3 scripts/serve-rom-index.py /caminho/para/jogos --port 9090 --bind 0.0.0.0
```

Use somente em uma rede confiável. O servidor permite mudar a pasta compartilhada sem autenticação. Restrinja o acesso no firewall e mantenha credenciais fora da pasta de jogos. Não exponha a porta à internet.

Em **Configurações → Rede**, informe o IP do computador na rede local e a porta 9090. Escolha a origem de rede ou mista e atualize a biblioteca.

### Capas por página

A TV pede `/index.json?view=library` para manter a busca, a ordenação e os favoritos sobre a biblioteca inteira. Com `cover_pages=true`, consulta `/api/covers?ids=...` apenas para os IDs que faltam no cache, na ordem da tela. O servidor aceita até 64 IDs por pedido. O índice completo continua em `/index.json`.

O mosaico usa 24 jogos e a lista usa 20. A TV prioriza a página visível e antecipa até duas páginas, uma por vez. Ao navegar, abandona o restante da janela anterior. As capas pendentes podem ser consultadas novamente após 30 segundos. O cache da TV fica em `Data/net-cache/covers/`.

Para preencher `.pcsx-covers/` no HD sem depender da TV, execute na raiz do projeto:

```bash
env -u PYTHONHOME -u PYTHONPATH python3 -u scripts/warm-rom-covers.py /caminho/para/jogos --workers 3 --page-size 12
```

O processo consulta fontes externas por título ou serial. Ao executar novamente, pula as capas prontas e os títulos marcados como indisponíveis. Use `--retry-unavailable` para tentar estes últimos novamente. O tamanho do lote do servidor é independente do modo de exibição da TV.

### Prioridade das fontes de capa

1. Reutilizar o cache do HD e a imagem local do jogo.
2. Consultar o [ScreenScraper API v2](https://www.screenscraper.fr/webapi2.php) por título no sistema 57 (PlayStation). A busca conserva a edição e exige uma correspondência única. Prefere capa 2D da região do jogo, seguida de outras regiões e depois capa 3D.
3. Consultar o PSX DataCenter pelo serial conhecido ou inferido.
4. Tentar os repositórios por serial (xlenore, mirror, AC9892 e Utogu9).
5. Procurar no Libretro por título, variantes e aliases.

O servidor lê `~/.config/pcsx-screenscraper.json` com permissão `0600`. Use as chaves JSON `devid` e `devpassword`. As chaves de usuário `ssid` e `sspassword` são opcionais. Não use a senha de depuração. O arquivo fica fora da pasta compartilhada e do repositório.

No lote principal, os trabalhadores compartilham uma conexão lógica com o ScreenScraper e fazem uma requisição por vez. Quando faltam credenciais, não há correspondência ou a imagem é inválida, a busca continua nas fontes seguintes. Se a cota diária acabar, o restante do lote usa as alternativas. Falhas temporárias suspendem as consultas ao ScreenScraper por 30 segundos após as tentativas internas. Para consultar somente os títulos marcados como indisponíveis, execute:

```bash
env -u PYTHONHOME -u PYTHONPATH python3 -u scripts/warm-rom-covers.py /caminho/para/jogos --screenscraper-only
```

Essa etapa envia títulos de jogos, sem enviar os discos. Faz uma requisição por vez, espera em caso de HTTP 429 e interrompe em caso de cota diária (430/431). Se precisar retomar, repita o comando. O manifesto registra `source=screenscraper` no sucesso ou `screenscraper_checked=true` quando não há capa compatível. Adicione `--retry-unavailable` ao comando acima para rever resultados negativos.
