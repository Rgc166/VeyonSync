# Guia de credenciamento (Veyon Sync 2.2.3)

Credenciar é ligar um computador de aluno (STD) ao computador do professor (THC). Faz-se uma vez por computador.

## O que mudou na 2.2.3

Antes, cada código servia para um computador e o professor precisava voltar ao THC para gerar outro. Agora o professor clica **Iniciar credenciamento** uma vez e o THC mostra um código novo sozinho depois de cada computador credenciado.

## Passo a passo

**No professor (THC)**

1. Abra **Credenciamento**.
2. Exporte o **arquivo de ligação** (.vsync) e leve para os alunos (pendrive). O mesmo arquivo serve para todos.
3. Clique **INICIAR CREDENCIAMENTO**. Aparece um código de 8 dígitos.

**Em cada aluno (STD)**

1. Abra **Credenciar este computador** e escolha o arquivo de ligação.
2. Preencha o **número do PC** (ex.: `3` ou `PC03`).
3. Se quiser, preencha o **alias** — o nome de etiqueta do computador (ex.: `LAB-03`).
4. Digite o **código que está na tela do professor agora** e clique **Credenciar computador**.

Assim que o aluno é credenciado, o código da tela do professor troca. Vá para o próximo computador e use o código novo.

**Quando terminar**, clique **PARAR CREDENCIAMENTO** no professor.

## Regras do código

| Situação | O que acontece |
|---|---|
| Aluno credenciado com sucesso | O código usado deixa de valer e outro aparece no professor |
| Código digitado errado | Nada muda: o código do professor continua o mesmo |
| 5 erros em 1 minuto no mesmo computador | Aquele computador espera 1 minuto |
| Código parado há 15 minutos | É trocado sozinho (só com o credenciamento aberto) |
| Dois computadores usam o mesmo código ao mesmo tempo | Só um é credenciado; o outro usa o código novo |
| Número do PC ou alias já usado por outro computador | O aluno é avisado; o código **não** é gasto |
| Falha de rede no meio | O aluno mostra a falha (nunca "concluído"); repita com o código que estiver na tela do professor |

## Parar e iniciar

- **Parar** invalida o código que estava na tela e recusa novos credenciamentos. Os computadores já credenciados, os certificados e o histórico não mudam.
- **Iniciar** abre de novo e mostra um código novo. Um código de antes da parada não volta a valer.
- Depois de reiniciar o computador do professor, o estado (aberto ou parado) é mantido.

## Alias

- Letras, números, hífen e sublinhado, até 32 caracteres. Exemplos: `LAB-01`, `LAB-02`, `PROFESSOR-01`.
- É opcional. Sem alias, o computador aparece com o nome de sempre.
- Dois computadores do mesmo laboratório não podem ter o mesmo alias.
- O alias vira o **nome amigável** do computador no THC (o mesmo campo de *Computadores → Renomear*); dá para trocar depois por lá.
- Credenciar de novo um computador que já tem alias não apaga o alias, a menos que você digite outro.

## Histórico

Tudo fica registrado em **Histórico** com o tipo *Credenciamento*: início, parada, código trocado por expiração e código trocado depois de cada computador.

## Compatibilidade

- Aluno 2.2.2 ou anterior com professor 2.2.3: funciona; só não envia alias.
- Aluno 2.2.3 com professor antigo: funciona; o alias é ignorado e o professor continua gerando código manualmente.
- O código também autoriza outro professor (Integração → Outros laboratórios), como antes.
