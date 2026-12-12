@echo off
setlocal
set MSG=%*
if "%MSG%"=="" set MSG=update
git add -A
git commit -m "%MSG%"
if errorlevel 1 echo Nothing to commit
git remote remove origin 2>nul
git remote add origin https://github.com/HBrOcean/Hozine.git
git push -u origin main --tags
pause
