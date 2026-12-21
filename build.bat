@echo off
setlocal
cd /d "%~dp0"
REM ==========================================================================
REM  Compile newback puis cree l'installateur.
REM  Resultats :
REM    publish\newback.exe        (l'appli seule)
REM    setup\newback-V1-Setup.exe    (l'installateur a distribuer)
REM  Necessite le SDK .NET 11 : https://dotnet.microsoft.com/download/dotnet/11.0
REM ==========================================================================

REM SDK .NET 11 present ? Sinon installation avec winget
dotnet --list-sdks 2>nul | findstr /b "11." >nul
if errorlevel 1 (
  echo SDK .NET 11 introuvable : installation avec winget...
  winget install -e --id Microsoft.DotNet.SDK.11 --silent --accept-package-agreements --accept-source-agreements
  set "PATH=%ProgramFiles%\dotnet;%PATH%"
)

echo [1/2] Compilation de newback...
dotnet publish newback.csproj -c Release -r win-x64 --self-contained false ^
  -p:PublishSingleFile=true -p:PublishReadyToRun=true -o publish
if errorlevel 1 (
  echo.
  echo *** La compilation a echoue. ***
  pause
  exit /b 1
)

echo.
echo [2/2] Creation de l'installateur...
dotnet build installer\Setup.csproj -c Release -o installer\obj\sortie --nologo -v q
if errorlevel 1 (
  echo.
  echo *** La creation de l'installateur a echoue. ***
  pause
  exit /b 1
)
if not exist setup mkdir setup
copy /y installer\obj\sortie\newback-Setup.exe setup\newback-V1-Setup.exe >nul

echo.
echo OK :
echo   publish\newback.exe
echo   setup\newback-V1-Setup.exe
pause
exit /b 0
