param([switch]$Test,[switch]$Preview,[switch]$ClipboardTest)
$ErrorActionPreference = 'Stop'
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$meta="$env:WINDIR\System32\WinMetadata"
$refs=@('System.Runtime','System.Runtime.InteropServices.WindowsRuntime','System.Runtime.WindowsRuntime','System.Threading.Tasks','System.Collections','System.ObjectModel','System.Web.Extensions','System.Xaml','System.Drawing','System.Windows.Forms','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework') | ForEach-Object {"/r:$fx\$_.dll"}
$refs+=@('Windows.Foundation','Windows.UI','Windows.ApplicationModel','Windows.Devices','Windows.Data','Windows.Storage','Windows.System') | ForEach-Object {"/r:$meta\$_.winmd"}
function Invoke-Compiler {
    & "$fx\csc.exe" /nologo /utf8output /optimize+ /warn:4 /platform:x64 @refs @args
    if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
}
Push-Location -LiteralPath $PSScriptRoot
try {
    if ($Test) {
        Invoke-Compiler /out:Tests.exe PhoneFeed.cs OtpParser.cs PreviewFeed.cs Tests.cs NoticeOptions.cs SystemNotice.cs PrivateClipboard.cs
        & .\Tests.exe
        if ($LASTEXITCODE -ne 0) {throw 'Tests failed'}
    }
    if ($ClipboardTest) {
        Invoke-Compiler /out:ClipTests.exe PrivateClipboard.cs OtpParser.cs ClipTests.cs
        & .\ClipTests.exe --expiry
        if ($LASTEXITCODE -ne 0) {throw 'Isolated clipboard tests failed'}
    }
    $common=@('/resource:Main.xaml,Main.xaml','/resource:Banner.xaml,Banner.xaml','/resource:CodeHelper.ico,CodeHelper.ico','NoticeOptions.cs','SystemNotice.cs','CopyBanner.cs','App.cs','PrivateClipboard.cs','PhoneFeed.cs','PreviewFeed.cs','OtpParser.cs')
    if ($Preview) {
        Invoke-Compiler /define:PREVIEW /out:Preview.exe @common
        & .\Preview.exe
        if ($LASTEXITCODE -ne 0) {throw 'Preview failed'}
    }
    Invoke-Compiler /target:winexe /out:CodeHelper.exe /win32icon:CodeHelper.ico @common
} finally { Pop-Location }
