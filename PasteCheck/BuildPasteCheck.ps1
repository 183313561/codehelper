$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32icon:..\CodeHelper.ico /out:..\PasteCheck.exe PasteCheck.cs
    if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
} finally { Pop-Location }
