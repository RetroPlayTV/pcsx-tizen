# PCSX TV 5.0.2 • versão candidata para a QN90B

O código de produção fica em `tizen/dotnet-host`. A V5 mantém C# e NUI, o núcleo PCSX ReARMed e o identificador org.luziberto.pcsxtizen.

## Primeiro uso

O idioma inicial é inglês. Em **Settings → SYSTEM → Language** (Configurações → SISTEMA → Idioma), pressione OK para abrir a lista. Escolha **Português**, **English** ou **Español** com as setas. OK aplica e salva a escolha em `locale.txt`. Voltar cancela.

**Gamepad** — Use o direcional para mover o foco, **A / ×** para confirmar e **B / ○** para voltar ou cancelar. **Select + Start** abre a pausa durante o jogo. Na transferência de rede, **B / ○** cancela o download.

- Para buscar a partir de um jogo, use **B / ○ → ↑** e escolha **Buscar**. As abas dão a volta. No teclado, **X / □** apaga, **Y / △** insere espaço e **Start** aplica a busca. As mesmas ações ficam na última linha. Voltar descarta a edição.
- **LB/RB (L1/R1)** mudam de aba nos ajustes e de página nas listas de vídeo. Na edição do IP, alteram o grupo selecionado em 10 e **LT/RT (L2/R2)** em 50. Na porta, os saltos são de 100 e 1000.
- Com o foco em um jogo, segure **Select** para ver os atalhos de perfil global, filtro e origem. Na pausa, **B / ○** retorna ao item anterior. Na oferta de retomada, esse botão começa sem carregar o estado. As confirmações de saída, substituição, carregamento e exclusão da pausa começam em **Cancelar**.

1. Em **Menu → Controle 1 / Controle 2**, pressione OK para alternar entre Digital, DualShock e Analog Joystick. Abra novamente o jogo. Para salvar uma escolha específica use **Biblioteca → Opções do jogo → Controle 1 / Controle 2**. Global volta a seguir o Menu.
2. Mantive Digital como padrão de compatibilidade. Nesse modo o analógico esquerdo reproduz o direcional. Em DualShock os dois eixos de cada alavanca seguem independentes do direcional. O jogo precisa aceitar o controle e pode começar em modo digital. Analog Joystick é o protocolo do joystick de voo do PS1.
3. Com dois dispositivos joydev físicos reconhecidos (botões Sul e Leste), cada porta usa somente seu dispositivo Linux. A ordem é reservada antes do primeiro toque e preserva as portas já atribuídas. O registro pad_mode=joydev_pair indica a seleção desse modo quando o rastreamento está ativo. A correção de quadrado e triângulo se aplica ao par nos dispositivos Xbox ou X-Box com índices 2 e 3 mapeados para 307 e 308. Teste primeiro P2 sozinho, depois P1 sozinho e por fim segure direções opostas nos dois. Solte apenas uma e confira se a outra continua ativa.
4. Sem dois controles físicos reconhecidos pelo Linux, permanece o modo anterior. Quando os dois slots Samsung aparecem iguais, pressione um botão diferente no P2 uma vez. Isso distingue o segundo controle de um espelho. Depois os dois podem segurar a mesma tecla. Um controle único na segunda vaga é redirecionado a P1.
4. A biblioteca abre em **Mosaico** com 24 capas (8 × 3). A **Lista** mostra 20 jogos e a capa selecionada à direita. O contador indica a posição na coleção filtrada. OK inicia o jogo.
   - **Voltar** foca o botão Lista/Mosaico. Os botões de visualização e Atualizar ficam sob a grade ou sob a capa da lista. Ao lado do título selecionado, o símbolo de Wi-Fi indica um jogo da rede. USB e armazenamento interno têm ícones próprios. Selecione ↑ à esquerda do contador para voltar uma página ou ↓ à direita para avançar. OK na primeira ou última página permite dar a volta. Para chegar diretamente a ↑, use Voltar e ←. A origem permanece em Configurações → Rede. A biblioteca e os favoritos seguem a ordem A–Z, e Recentes segue a ordem de uso. A visualização fica salva em library-ui.txt. Atualizar preserva o cache e a última lista válida do mesmo servidor em caso de falha.
   - **A–Z**. Use o botão azul da TV ou → na borda direita dos jogos. Escolha uma inicial com ←/→. OK salta ao primeiro jogo dessa letra. # reúne números e símbolos. ↑ leva às abas e ↓ retorna aos jogos. A faixa ignora letras vazias e respeita a busca, os favoritos e os recentes.
   - **L2/R2 (LT/RT)** saltam entre letras. Em qualquer linha da lista, ← foca Lista/Mosaico e → foca a inicial do jogo. No mosaico, use ← na primeira capa ou → na última capa de qualquer fileira. ↓ retorna ao mesmo jogo sem mudar a seleção. **L1/R1 (LB/RB)**, CH−/CH+ ou Page Up/Page Down mudam de página.
   - **X / □ / verde** abre as opções do jogo. **Y / △ / amarelo** alterna o favorito. Com o direcional, use Voltar, ↑ e Configurações → Perfil do jogo selecionado.
5. Nas configurações, Voltar (B no Xbox ou círculo no PlayStation) retorna um nível e recupera o jogo selecionado ao sair. Também é possível pressionar ↑ na primeira opção ou ↓ na última para focar Voltar e confirmar com OK. Na tela Sobre, OK também volta. Nas opções, cima/baixo escolhem a linha e OK abre ou aplica. Esquerda/direita mudam de página nas sublistas de vídeo e na pausa. Em seletores, movem a escolha. Voltar cancela um seletor. O perfil global pede um segundo OK.

## Imagem e vídeo

- Para bordas cortadas, comece com 4:3, recortes zerados e zoom 100%. Examine a grade. Se a TV cortar a moldura, experimente 95% ou 90%. Abaixo de 100% a área de saída encolhe sem cortar a fonte. O modo 16:9 zoom ainda recorta intencionalmente. O tamanho inteiro pode arredondar em degraus. O ajuste não recupera pixels ausentes na imagem produzida pelo núcleo.
- Em Filtros e efeitos, ajuste nitidez adaptativa, redução de dithering, gama, contraste, brilho, saturação, scanlines e preservação de realces. Scale2x e o bilinear prévio de 25 a 100% são modos alternativos restritos a até 512 × 288. Para modos maiores, use a amostragem do NUI. Bilinear nítido já inclui reforço de nitidez.
- Comparar filtros divide a imagem entre fonte e efeitos. O enquadramento, a amostragem final e a resolução do núcleo permanecem comuns. A comparação e a GPU experimental não persistem depois de fechar o aplicativo. Nos jogos com perfil individual, apenas as opções listadas no editor individual sobrescrevem as globais.
- Durante a partida abra a pausa e selecione Vídeo. Visualizar sem painel esconde o menu até OK ou Voltar. Recuperar vídeo desliga o shader, recria a textura e reapresenta o quadro retido sem descarregar o jogo. Se o próprio núcleo gerar uma cena preta, essa operação pode não resolver.
- O Home recebido pelo aplicativo pede confirmação. Se o sistema abrir o Smart Hub e suspender o processo, a retomada da partida ativa abre a pausa. O sistema operacional controla a entrega de Home.

| Perfil | Comportamento |
|---|---|
| Original PS1 | 1×, pixels, dithering |
| Desempenho | 1×, pixels, sem dithering |
| Equilibrado | 1×, amostragem linear |
| HD 3D | 2× e ajuste de textura nos modos compatíveis |
| Pixel Perfect | 1×, pixels e escala vertical inteira em 4:3 |
| CRT Clássico | Scanlines com preservação de realces |
| TV 4K | 2× quando disponível, linear e nitidez 40%. A resolução da superfície depende do Tizen |
| Personalizado | Permite ajustes manuais a partir da configuração atual |

## Engenharia de vídeo

A etapa de CPU usa PicturePipeline na prévia e na partida. O filtro opera em RGBA antes da apresentação. A captura usa cópia contínua quando o passo das linhas coincide com a largura útil. Quando há preenchimento, copia só a largura útil por linha. O caminho PixelData já vinculado evita o upload paralelo para a textura. Ainda há cópias entre núcleo, snapshot e buffers do NUI.

O ensaio de GPU aplica um fragment shader pelo mapa Visual.Property.Shader do ImageView, sem GLWindow adicional. TvFragment.cs contém FXAA leve, nitidez adaptativa inspirada em CAS, CRT leve e Lanczos de dois lóbulos com 16 amostras. São implementações experimentais próprias. As rotinas de CPU continuam ativas se selecionadas. Para comparar custos, comece com Equilibrado e os filtros de CPU desligados. Não combine FXAA ou Lanczos com Scale2x no primeiro teste. Ative o HUD e compare a mesma cena por 60 s por configuração. Observe frames recebidos, enviados, descartados, tempo de conversão, filtro e upload. O HUD não mede tempo físico na GPU. Verifique se o efeito aparece e se pausa, foco, sobreposição e retorno do Smart Hub continuam corretos. Numa falha silenciosa de compilação do driver, use Recuperar vídeo.

O backend NEON anuncia GPU_CAP_SUPPORTS_2X em vendor/pcsx_rearmed/plugins/gpu_neon/psx_gpu_if.c. O frontend reserva a saída aprimorada de acordo com esse limite. Uma opção acima de 2× exigiria revisar rasterização, alocação e passos de linha. Aumentar a textura depois de renderizar não cria detalhe geométrico. UNAI possui implementação ARM no Makefile. Foi compilado e testado separadamente em x86-64, sem substituir o núcleo padrão. Não há comparação de velocidade no ARM.

PGXP e correção de perspectiva exigiriam rastrear precisão de coordenadas na CPU/GTE até os comandos e interpolação de textura na GPU. A apresentação NUI só recebe pixels. Widescreen real exige ajustes específicos de projeção e visibilidade, com preservação de HUD e vídeo por título. Os modos 16:9 atuais esticam ou recortam. Para texturas HD seria necessário identificar páginas da VRAM, paletas e alterações dinâmicas, controlar cache e licenciamento dos pacotes. Nenhuma dessas extensões está ativada. Referências técnicas em https://samsung.github.io/TizenFX/API9/api/Tizen.NUI.Visual.Property.html e https://github.com/stenzek/duckstation/wiki/Texture-Replacement.

## Verificação

- Na raiz, execute `dotnet test tests/PcsxTizenTv.Tests -c Release`, `dotnet run --project tizen/tests/PortableTests.csproj -c Release` e `dotnet build tizen/dotnet-host -c Release`. As verificações estáticas em `python3 tizen/tests/check_project.py` verificam a ausência de bin e obj antes da compilação.
- Em Linux com Mesa, `python3 tests/gles-smoke.py` compila, vincula, renderiza e lê oito variantes GLSL numa superfície de teste. O teste não carrega o compositor Samsung.
- Com CMake, make, rsync e compilador C, use `cmake -S . -B _build/host`, `cmake --build _build/host` e `ctest --test-dir _build/host --output-on-failure`. Para UNAI use outra pasta e adicione `-DPCSX_CORE_MAKE_ARGS=BUILTIN_GPU=unai` ao configurar. O teste controller_smoke usa um executável sintético mínimo e verifica as consultas libretro aos quatro eixos de ambas as portas.
- Para gerar o pacote ARM, consulte os scripts de build no README. Verifique o dynarec ari64 antes do empacotamento. A assinatura e a instalação na TV exigem configuração local.

## Pendências físicas

Validar na QN90B cada botão de ação pressionado por cinco segundos, soltura, diagonais e centro dos dois analógicos, P1 e P2 simultâneos, desconexão e reconexão. Em Castlevania e Mega Man X4 comparar a grade com o quadro em 4:3. Em Toy Story 2 comparar 1× e 2× na mesma sequência e observar as dimensões no HUD. A tela preta original não foi reproduzida. Nenhum resultado de laboratório confirma o firmware ou o controle real.
