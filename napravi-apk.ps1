# Pravi NaRedu.apk. Pokretanje: powershell -File napravi-apk.ps1
# shortcut: potpisan debug ključem ovog računara, napraviti pravi ključ pre Google Play-a.
param([switch]$Proba) # NaRedu-proba.apk: koristi server na računaru preko USB kabla, vidi README
$ErrorActionPreference = 'Stop'
$apk = if ($Proba) { "$PSScriptRoot\NaRedu-proba.apk" } else { "$PSScriptRoot\NaRedu.apk" }
if (-not $env:JAVA_HOME) { $env:JAVA_HOME = "$HOME\claude-alati\jdk21" }
if (-not $env:ANDROID_HOME) { $env:ANDROID_HOME = "$HOME\claude-alati\android-sdk" }
Set-Location "$PSScriptRoot\aplikacija"

if (-not (Test-Path node_modules)) { npm ci }
node kopiraj-lib.mjs
npx cap sync android
if ($LASTEXITCODE) { throw 'cap sync nije uspeo' }
if ($Proba) { Set-Content android/app/src/main/assets/public/js/config.js "export const SERVER = 'http://localhost:8830';" -Encoding ascii }
if (-not (Test-Path android/app/google-services.json)) { Write-Warning 'Nema google-services.json: aplikacija radi, ali bez push obavestenja.' }

Set-Content android/local.properties ('sdk.dir=' + ($env:ANDROID_HOME -replace '\\', '/')) -Encoding ascii
Push-Location android
.\gradlew.bat assembleDebug --no-daemon
$code = $LASTEXITCODE
Pop-Location
if ($code) { throw 'gradle build nije uspeo' }

Copy-Item android/app/build/outputs/apk/debug/app-debug.apk $apk -Force
"Gotovo: $apk ({0:N1} MB)" -f ((Get-Item $apk).Length / 1MB)
