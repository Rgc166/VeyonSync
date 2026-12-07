@echo off
setlocal
title Veyon Sync - Gerar atualizacao
cd /d "%~dp0"
rem Sem argumentos: modo simples (nao pergunta nada). Gera os pacotes assinados da versao do projeto e abre a
rem pasta dist\Releases\<versao>\PARA-O-GITHUB com os arquivos para arrastar na Release + COMO-PUBLICAR.txt.
rem Com argumentos (ex.: -Version 2.2.5): modo completo de antes, com perguntas e opcao de publicar pelo gh.
if "%~1"=="" (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\publish.ps1" -Simple
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\publish.ps1" %*
)
echo.
if errorlevel 1 (echo Terminou com ERRO. Veja o log indicado acima.) else (echo Terminou.)
pause
