@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_CLI_HOME=%CD%"
set "APPDATA=%CD%"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_GENERATE_ASPNET_CERTIFICATE=false"
set "DOTNET_NOLOGO=1"
if not exist out mkdir out
echo BUILD_PENDING > out\status.log
dotnet build tests -c Release -warnaserror -v:q > out\build.log
if errorlevel 1 (
  echo BUILD_FAILED > out\status.log
  type out\build.log
  exit /b 1
)
dotnet tests\bin\Release\net10.0\Verify.dll > out\check.log
if errorlevel 1 exit /b 1
dotnet build plugin -c Release -warnaserror -v:q >> out\build.log
if errorlevel 1 (
  echo CLIENT_BUILD_FAILED > out\status.log
  type out\build.log
  exit /b 1
)
dotnet tests\bin\Release\net10.0\Verify.dll --client >> out\check.log
if errorlevel 1 exit /b 1
type out\check.log


