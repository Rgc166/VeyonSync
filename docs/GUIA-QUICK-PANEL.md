# Guia do Quick Panel (Veyon Sync 2.2.3)

O Quick Panel é o painel pequeno do professor. Ele fica na bandeja do Windows (os ícones perto do relógio) e abre com um clique no ícone do Veyon Sync.

## Abrir e fechar

- **Abrir:** clique no ícone **V** azul na bandeja. Se ele não aparecer, clique na setinha **^** da bandeja; para deixar sempre visível, arraste o ícone para a barra.
- **Esconder:** clique fora do painel, aperte **Esc** ou use a setinha no canto superior direito. O painel continua na bandeja.
- **Sair de vez:** botão direito no ícone → *Fechar o painel*. Ele volta no próximo login ou pelo Menu Iniciar → **Veyon Sync - Painel rápido**.

A luz do ícone mostra o estado: **verde** todos os computadores ligados, **amarela** algum sem comunicação, **cinza** o serviço do Veyon Sync não respondeu.

## Só leitura e desbloqueado

O painel abre em **SÓ LEITURA**: mostra a sala, mas não muda nada e **não mostra o código de credenciamento**. Qualquer pessoa sentada no computador do professor vê apenas isso.

Para usar o código, as ações e a energia, clique em **SÓ LEITURA** (o cadeado). O Windows pede permissão **uma vez**; o painel reabre como **LIBERADO**. Para travar de novo, clique em **LIBERADO**.

| Sem desbloquear | Só desbloqueado |
|---|---|
| Quantos ligados / sem comunicação | Ver e trocar o código de credenciamento |
| Mapa da sala | Iniciar e parar o credenciamento |
| Atividades recentes | Trocar alias |
| Abrir Veyon, ferramentas e atalhos | Coletar dados, ligar e desligar computadores |

## As seis abas

**INÍCIO** — contadores, o **mapa da sala** e as atividades recentes. Cada quadrinho é um computador, na posição em que está no mapa do Veyon Sync (THC → *Mapa da sala*): filete **verde** = ligado, **vermelho** = sem comunicação. Passe o mouse para ver nome e última comunicação; clique para escolher o computador e coletar os dados dele ou trocar o alias. Computadores que ainda não foram colocados no mapa aparecem embaixo. Para arrumar as posições, use *Mapa da sala* no Veyon Sync THC.

**CREDENC.** — o mesmo credenciamento do THC, em tamanho de bolso: código que troca sozinho, **PARAR** e **INICIAR**, alias dos computadores e as últimas operações. Detalhes no *Guia de credenciamento*.

**VEYON** — as ferramentas oficiais encontradas neste computador (Veyon Master, Veyon Configurator) com o botão **ABRIR**, e a versão e o estado do serviço do Veyon. As ferramentas de linha de comando (CLI e WCLI) aparecem como disponíveis, sem botão.

**PLUGINS** — os módulos instalados. Veja o *Guia de plugins*.

**AÇÕES** — Coletar dados, Integrar no Veyon (abre a prévia no THC; nada é aplicado sem confirmar lá), Abrir Veyon, Abrir Veyon Sync, e a **energia da sala**:

- **LIGAR TODOS** envia o sinal de ligar (Wake-on-LAN) aos computadores sem comunicação. Só funciona em computadores com Wake-on-LAN ativado na BIOS e ligados por cabo.
- **DESLIGAR TODOS** pede confirmação e desliga pelo Veyon os computadores que estão ligados. O computador do professor nunca é desligado.

O resultado (quantos enviados, falhas e ignorados) aparece na própria aba e no Histórico do THC, tipo *Energia*.

**CONFIG.** — opacidade, posição, tamanho compacto, iniciar com o Windows, manter aberto ao clicar fora, quais abas mostrar e os atalhos do mini menu.

## Mini menu (Quick Launcher)

São os botões de atalho da aba Início.

- **Adicionar programa:** botão **+** do mini menu (ou *Adicionar programa…* em Config.) e escolha o `.exe` ou o atalho.
- **Adicionar ferramenta do Veyon ou módulo:** nas abas Veyon e Plugins, clique **+ ADICIONAR AO MINI MENU**.
- **Nome, categoria e ícone:** em Config., edite os campos do atalho. O botão do ícone alterna entre o ícone do próprio programa e os símbolos do painel.
- **Ordem:** setas ▲ ▼. **Remover:** lixeira — remove só o atalho, o programa continua instalado.
- **Perfis:** *Professor*, *Técnico* e *Administrador* guardam conjuntos de atalhos separados.

Os atalhos sempre abrem como usuário comum, mesmo com o painel desbloqueado. Um atalho só abre como administrador se você marcar **como administrador** nele — e o Windows pede permissão na hora.

## Onde ficam as preferências

`%AppData%\VeyonSync\QuickPanel\prefs.json` (por usuário do Windows). Apagar o arquivo volta tudo ao padrão; nada do laboratório é perdido.

## Se algo não funcionar

| O que aparece | O que fazer |
|---|---|
| "Serviço indisponível" na barra de baixo | O serviço do Veyon Sync THC está parado. Abra o Veyon Sync THC ou reinicie o computador |
| Ícone não aparece na bandeja | Menu Iniciar → *Veyon Sync - Painel rápido*. Confira em Config. se *Iniciar com o Windows* está marcado |
| "Desbloqueio cancelado" | Você respondeu Não ao aviso do Windows. Clique no cadeado de novo |
| Ligar todos não liga | Wake-on-LAN desativado na BIOS, computador no Wi-Fi ou sem MAC registrado (o resultado diz qual) |
| Desligar falha em algum computador | O Veyon daquele computador não aceitou o comando (serviço do Veyon parado ou chave de autenticação diferente). Teste pelo Veyon Master |
