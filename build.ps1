param([switch]$Checks)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$meta=(Get-ChildItem "$([Environment]::GetFolderPath('ProgramFilesX86'))\Windows Kits\10\UnionMetadata\10.*\Windows.winmd" | Sort-Object FullName -Descending | Select-Object -First 1).FullName
if(!$meta){throw 'Install Windows 10/11 SDK first.'}
$refs=@('System','System.Core','System.Management','System.Drawing','System.Windows.Forms','System.Xml','System.Xaml','System.Runtime.WindowsRuntime','System.Runtime','System.Runtime.InteropServices.WindowsRuntime','WPF\PresentationCore','WPF\WindowsBase','WPF\PresentationFramework') | ForEach-Object { "/r:$fx\$_.dll" }
$extra=@()
if(Test-Path Main.cs){$extra=@('Main.cs','/resource:Panel.xaml','/win32icon:Light.ico','/main:Light','/win32manifest:Light.manifest')}
$target='Luma.exe'
if($Checks){$extra+='/define:CHECKS';$target='Checks.exe'}
& "$fx\csc.exe" /nologo /codepage:65001 /optimize+ /platform:x64 /target:winexe "/out:$target" "/r:$meta" @refs Capture.cs @extra
if($LASTEXITCODE){throw 'Build failed'}
