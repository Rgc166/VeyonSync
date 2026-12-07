# Guia de módulos (plugins) — Veyon Sync 2.2.4

Um módulo é um programa separado que aparece no **Toolkit** (na categoria do `plugin.json`) e na aba **Plugins** do Quick Panel, e pode virar botão do mini menu. Ele roda em **outro processo**: se der erro, o Veyon Sync continua funcionando.

Para usar o Toolkit no dia a dia, veja o [Guia do Toolkit](GUIA-TOOLKIT.md). Este guia é para quem **cria ou instala** módulos.

## Instalar

**Pelo Toolkit (recomendado):** Toolkit → **Central de Módulos** → **Instalar módulo (.zip)**. O pacote é conferido antes de copiar e a versão anterior do mesmo módulo fica guardada em `_backup`. Precisa do painel desbloqueado.

**À mão:** copie a pasta do módulo para `C:\ProgramData\VeyonSync\Plugins` (precisa de permissão de administrador — de propósito: só administradores gravam nessa pasta) e aperte **F5** no Toolkit.

## Desinstalar e desativar

- **Pelo Toolkit:** Central de Módulos → **DESATIVAR** / **ATIVAR** / **REMOVER**. Remover move a pasta para `Plugins\_backup` (dá para recuperar).
- **À mão:** apague a pasta, ou crie um arquivo vazio `desativado.txt` dentro dela para desativar sem apagar.

Atalhos do mini menu que apontavam para um módulo removido ficam esmaecidos; remova-os em Configurações do painel.

## Estrutura de um módulo

```
C:\ProgramData\VeyonSync\Plugins\
  relatorio-diario\
    plugin.json
    Relatorio.exe
```

`plugin.json`:

```json
{
  "id": "relatorio-diario",
  "name": "Relatório diário",
  "version": "1.0.0",
  "description": "Gera o resumo de uso da sala",
  "category": "Reports Center",
  "entry": "Relatorio.exe",
  "args": "",
  "requiresAdmin": false,
  "minVersion": "2.2.4",
  "requires": []
}
```

| Campo | Obrigatório | Regra |
|---|---|---|
| `id` | sim | minúsculas, números, ponto e hífen (2 a 64); único entre os módulos |
| `name` | sim | nome que aparece no Toolkit e no painel |
| `entry` | sim | arquivo a abrir, **dentro da pasta do módulo**: `.exe`, `.ps1`, `.bat` ou `.cmd` |
| `category` | não | decide a categoria no Toolkit (tabela abaixo); vazio ou desconhecido = "Outros" |
| `version`, `description`, `args` | não | texto livre; use `version` X.Y.Z para o Toolkit saber quando é atualização |
| `requiresAdmin` | não | `true` = o Toolkit pede confirmação e o Windows pede permissão ao abrir |
| `minVersion` | não | menor versão do Veyon Sync aceita |
| `requires` | não | ids de outros módulos que precisam estar instalados e ativos |

### Categoria (`category`)

Aceita o nome em inglês ou em português (sem diferenciar maiúsculas):

| Categoria no Toolkit | Valores aceitos |
|---|---|
| Controle do Veyon | `Veyon Control`, `veyon`, `Controle do Veyon` |
| Gestão do Windows | `Windows Management`, `windows`, `Gestão do Windows`, `manutenção` |
| Central de Módulos | `Module Center`, `módulos` |
| Automação | `Automation Center`, `automation`, `automação` |
| Tempo e Aula | `Time Center`, `time`, `tempo`, `horário`, `aula` |
| Tarefas e Implantação | `Task & Deployment`, `deployment`, `tarefas`, `implantação` |
| Relatórios | `Reports Center`, `reports`, `relatórios` |
| Diagnóstico | `Diagnostics`, `diagnostic`, `diagnóstico` |

## Empacotar para instalar pelo Toolkit

Compacte a **pasta do módulo** (botão direito → Enviar para → Pasta compactada). O `plugin.json` pode ficar na raiz do ZIP ou dentro de uma pasta única. Limites: 300 MB descompactado e 5000 arquivos. Um ZIP = um módulo.

## Quando um módulo é recusado

O Toolkit mostra o motivo em amarelo e não oferece o botão ABRIR:

- `plugin.json` ilegível ou sem `id`, `name` ou `entry`;
- arquivo de entrada ausente, de tipo não aceito ou apontando para fora da pasta do módulo;
- versão do Veyon Sync menor que `minVersion`;
- dependência (`requires`) ausente ou desativada;
- dois módulos com o mesmo `id`.

## Exemplos que vêm no pacote

`Diagnóstico do Veyon` (`diagnostico-veyon`, PowerShell, só leitura) e `Cronômetro de aula` (`cronometro-aula`, PowerShell com janela WPF). O código-fonte deles está em `src\modulos` e serve de modelo.

Dica para scripts `.ps1`: salve em **UTF-8 com BOM** para os acentos aparecerem no PowerShell 5.1 do Windows.

## Limites desta versão

- Não há loja on-line de módulos: instala-se por ZIP ou copiando a pasta.
- Um módulo não recebe dados do Veyon Sync automaticamente; ele é um programa independente (pode usar `veyon-wcli`, PowerShell etc.).
- Scripts `.ps1` são abertos pelo PowerShell do Windows com a política de execução ignorada só para aquele script.
- Módulos rodam neste computador. Executar nas estações dos alunos é função do VeyonSync ToolKit (Central de Tarefas).
