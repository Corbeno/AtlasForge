@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet watch run
set "result=%errorlevel%"
popd
exit /b %result%
