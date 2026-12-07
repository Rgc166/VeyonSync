# Guia de extensões — VeyonSync THC

Extensões são produtos **independentes** que o VeyonSync ajuda a instalar e atualizar. A primeira é o **VeyonSync ToolKit** (limpeza, manutenção, aplicativos e administração das estações).

## Onde fica
**Atualizações** → cartão *"Nova extensão disponível"* (enquanto não estiver instalada) e aba **Extensões**.

## Instalar
1. **Conhecer extensão** mostra versão, tamanho, requisitos, funcionalidades e novidades.
2. **Instalar VeyonSync ToolKit**: com o pacote publicado no GitHub, o THC baixa, confere o SHA-256 informado no catálogo, extrai com proteção de caminhos, confere cada arquivo do pacote e executa o instalador da extensão. Sem pacote publicado (ou sem internet), use **Instalar de arquivo ZIP** com o `VeyonSync-ToolKit-vX.Y.Z.zip`.
3. Nada é instalado sem o clique do administrador. O THC precisa estar aberto como administrador.

## Atualizar, restaurar, desinstalar
- Quando o catálogo tiver uma versão maior, a aba mostra **Atualização disponível**, o changelog e o botão **Atualizar**. Configurações e histórico da extensão são preservados.
- **Restaurar versão anterior** volta para a versão guardada na última atualização.
- **Desinstalar** remove apenas o que o instalador da extensão registrou.

## Independência do Core
- A extensão fica em `Program Files\VeyonSync ToolKit` e `ProgramData\VeyonSync ToolKit`; o Core só lê `ProgramData\VeyonSync\Extensions\<id>.json`.
- Atualizar o Core não altera a extensão; atualizar a extensão não altera arquivos do Core.
- Catálogo: asset `veyonsync-extensions.json` numa Release do repositório configurado em **Configurações → Atualizações** (repositório público, sem token). A Release da extensão **não** deve ser marcada como *latest* (o atualizador do Core usa a *latest*).

Diagnóstico de falhas: `C:\ProgramData\VeyonSync\Extensions\logs`.
