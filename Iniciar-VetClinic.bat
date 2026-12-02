@echo off
title VetClinic
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo.
  echo  Falta instalar el SDK de .NET 10 ^(dotnet-sdk-10.0.404-win-x64.exe^).
  echo  Instalalo, cierra esta ventana y vuelve a abrir este archivo.
  echo.
  pause
  exit /b
)
if "%VETCLINIC_SECRET_KEY%"=="" (
  echo.
  set /p VETCLINIC_SECRET_KEY= Pega la clave VETCLINIC_SECRET_KEY y presiona Enter: 
)
echo.
echo  Iniciando VetClinic... la primera vez tarda 1-2 minutos.
echo  El navegador se abrira solo en http://localhost:5080
echo  Para detener la app cierra esta ventana.
echo.
start "" cmd /c "timeout /t 30 >nul & start http://localhost:5080"
dotnet run --project src\VetClinic.Web\VetClinic.Web.csproj --urls http://localhost:5080
pause
