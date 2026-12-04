@echo off
rem Machine-wide NuGet registration (used when the MSI runs with ALLUSERS=1).
rem Writes %ProgramData%\NuGet\Config\amoyfeels-local.config — NuGet's machine-wide
rem config location on Windows. Idempotent (rewrites the same single-source file).
set CFG=%ProgramData%\NuGet\Config
if not exist "%CFG%" mkdir "%CFG%"
(
echo ^<configuration^>
echo   ^<packageSources^>
echo     ^<add key="amoyfeels-local" value="%~dp0" /^>
echo   ^</packageSources^>
echo ^</configuration^>
) > "%CFG%\amoyfeels-local.config"
