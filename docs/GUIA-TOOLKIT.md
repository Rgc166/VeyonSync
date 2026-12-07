# Guia do Toolkit — Veyon Sync 2.2.4

O Toolkit reúne numa janela só tudo o que o professor e o técnico usam no laboratório, organizado em 8 categorias. Ele faz parte do Quick Panel do Veyon Sync THC (computador do professor).

## Abrir

- **Quick Panel → aba Plugins → ABRIR TOOLKIT**, ou
- clique com o botão direito no ícone do Veyon Sync na bandeja → **Abrir Toolkit**.

A janela pode ficar aberta junto com o painel. Teclas: **Ctrl+F** busca, **Esc** limpa a busca, **F5** atualiza a lista.

## As 8 categorias

| Categoria | O que aparece |
|---|---|
| **Controle do Veyon** | Veyon Master, Veyon Configurator, Integração com o Veyon, Credenciamento e Energia da sala (ligar/desligar todos) |
| **Gestão do Windows** | Limpeza, Armazenamento, Reparo do Windows e Papéis de parede *(VeyonSync ToolKit)* |
| **Central de Módulos** | Instalar, ativar, desativar e remover módulos; estado da extensão VeyonSync ToolKit; últimas execuções |
| **Automação** | Central de Tarefas *(VeyonSync ToolKit)* e módulos de automação |
| **Tempo e Aula** | Cronômetro de aula e outros módulos de horário |
| **Tarefas e Implantação** | Atualizações e extensões; Aplicativos, Projetos e Estações *(VeyonSync ToolKit)* |
| **Relatórios** | Computadores, Histórico e Mapa da sala; Histórico do ToolKit |
| **Diagnóstico** | Erros; Driver Doctor e Rede *(VeyonSync ToolKit)*; Diagnóstico do Veyon |

Cada cartão tem uma etiqueta de origem:

- **VEYON SYNC** — abre a interface completa do THC já na página certa (o Windows pede permissão, como sempre).
- **VEYON** — programa oficial do Veyon instalado neste computador.
- **TOOLKIT** — tela do VeyonSync ToolKit (extensão opcional). Sem a extensão, o cartão mostra *Requer a extensão VeyonSync ToolKit* e o botão **COMO INSTALAR** leva a THC → Atualizações → Extensões.
- **MÓDULO** — programa instalado na pasta de módulos.

**+ MINI MENU** cria um botão para a ferramenta na aba Início do painel.

## Só leitura × desbloqueado

Abrir ferramentas funciona sempre. **Instalar, ativar, desativar e remover módulos** exige o painel desbloqueado: clique em **DESBLOQUEAR** na barra lateral do Toolkit e confirme o aviso do Windows. O Toolkit reabre na mesma categoria.

## Central de Módulos

**Instalar módulo (.zip)** — escolha o pacote. O Toolkit confere o pacote antes de copiar qualquer arquivo e mostra o resumo (id, versão, categoria, arquivo que abre, tamanho, dependências). Se já houver um módulo com o mesmo id, ele é **atualizado** e a versão anterior fica guardada.

Um pacote é recusado, sem mexer em nada, quando:

- não tem `plugin.json` na raiz (ou dentro de uma pasta única), ou tem mais de um;
- tem caminho com `..`, caminho absoluto ou arquivos fora da pasta do módulo;
- o arquivo de entrada não está no pacote ou não é `.exe`, `.ps1`, `.bat` ou `.cmd`;
- o id é inválido, falta o nome, ou exige uma versão do Veyon Sync mais nova;
- passa de 300 MB ou de 5000 arquivos.

**Desativar** deixa o módulo na pasta, mas fora de uso (cria `desativado.txt`). **Remover** move a pasta para `C:\ProgramData\VeyonSync\Plugins\_backup` — para recuperar, copie a pasta de volta. As três cópias mais recentes de cada módulo ficam guardadas.

## Módulos que vêm com o Veyon Sync

| Módulo | Categoria | O que faz |
|---|---|---|
| **Diagnóstico do Veyon** | Diagnóstico | Confere os serviços do Veyon e do Veyon Sync, as portas 11100 e 5443, versões, a extensão ToolKit, rede, firewall e disco. Só lê. Salva `diagnostico-veyon_<PC>_<data>.txt` na Área de Trabalho e abre no Bloco de Notas. |
| **Cronômetro de aula** | Tempo e Aula | Contagem regressiva grande para projetar. Atalhos de 5 a 50 min, ±1 min, pausa. Teclas: Espaço iniciar/pausar, R zerar, F11 tela cheia, T sempre visível. |

Eles são instalados pelo serviço do Veyon Sync THC na primeira vez e atualizados só quando uma versão nova do Veyon Sync trouxer versão mais nova do módulo. **Se você remover um deles, ele não volta** nas próximas atualizações.

## Registro de execuções

Toda abertura pelo Toolkit e toda instalação, ativação ou remoção de módulo é registrada em `%LocalAppData%\VeyonSync\Toolkit\execucoes.jsonl` (por usuário; as 500 mais recentes). A Central de Módulos mostra as últimas oito.

## Problemas comuns

| Sintoma | O que fazer |
|---|---|
| Cartões TOOLKIT dizem "Requer a extensão" | Instale o VeyonSync ToolKit em THC → Atualizações → Extensões (ou pelo `Instalar.bat` do pacote do ToolKit). |
| Módulo aparece em amarelo, sem ABRIR | O motivo está escrito no cartão (arquivo ausente, versão mínima, dependência desativada…). |
| "Instalação recusada" | O motivo aparece na barra de baixo da janela; nada foi alterado. |
| Atalho do mini menu esmaecido | O programa ou módulo foi removido; apague o atalho em Configurações do painel. |

Criar um módulo novo: veja o [Guia de módulos](GUIA-PLUGINS.md).
