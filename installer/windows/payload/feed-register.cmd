@echo off
rem Registers the shared feed as user-scope NuGet source "amoyfeels-local".
rem Idempotent: never re-adds or clobbers an existing registration.
dotnet nuget list source | findstr /i amoyfeels-local >nul 2>&1 && goto :eof
dotnet nuget add source "%~dp0" --name amoyfeels-local
