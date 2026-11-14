@echo off
setlocal

cd /d "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo .NET SDK was not found. Install .NET SDK 8.0.204 and try again.
    pause
    exit /b 1
)

dotnet build "src\ASTROLoger.NINA.Connector\ASTROLoger.NINA.Connector.csproj" -c Release
if errorlevel 1 (
    echo.
    echo Build failed.
    pause
    exit /b 1
)

echo.
echo DLL ready: "%CD%\src\ASTROLoger.NINA.Connector\bin\Release\net8.0-windows\ASTROLoger.NINA.Connector.dll"
pause
