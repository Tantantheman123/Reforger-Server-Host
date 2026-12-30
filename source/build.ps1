# Builds Reforger Server Host with the compiler that ships with Windows.
#   build.ps1 -Out <folder>          builds "Reforger Server Host.exe"
#   build.ps1 -Out <folder> -Test    builds the self-test instead
param([Parameter(Mandatory)][string]$Out, [switch]$Test)
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
New-Item -ItemType Directory -Force $Out | Out-Null
$refs = "$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll",
        "$fw\System.Xaml.dll", "$fw\System.Web.Extensions.dll", "$fw\Microsoft.CSharp.dll", "$fw\System.Core.dll",
        "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll" | ForEach-Object { "/r:$_" }
$files = 'Core', 'Network', 'Rcon', 'Workshop', 'Getter', 'Motion', 'Terms', 'Join', 'App' | ForEach-Object { "$PSScriptRoot\$_.cs" }
if ($Test) { $kind = '/target:exe', '/main:RefHost.TestProgram', "/out:$Out\SelfTest.exe"; $files += "$PSScriptRoot\Test.cs" }
else { $kind = '/target:winexe', '/main:RefHost.Program', "/out:$Out\Reforger Server Host.exe" }
& "$fw\csc.exe" /nologo /platform:x64 /optimize+ "/win32icon:$PSScriptRoot\app.ico" @kind @refs "/res:$PSScriptRoot\Window.xaml,Window.xaml" @files
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
if (-not $Test) {
  # Sign the release with this app's own key (not AC Server Host's), so a later version can check that an update is real.
  # The key is locked to the maker's Windows account. Never share it.
  $kf = "$env:USERPROFILE\.reforger-server-host\update-signing-key.bin"
  if (-not (Test-Path $kf)) { Write-Warning 'No signing key: this build is not signed.'; return }
  Add-Type -AssemblyName System.Security
  $c = New-Object Security.Cryptography.CspParameters 24; $c.Flags = [Security.Cryptography.CspProviderFlags]::CreateEphemeralKey
  $r = New-Object Security.Cryptography.RSACryptoServiceProvider $c
  $r.FromXmlString([Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($kf), $null, 'CurrentUser')))
  $f = "$Out\Reforger Server Host.exe"; $b = [IO.File]::ReadAllBytes($f)
  $sig = $r.SignHash([Security.Cryptography.SHA256]::Create().ComputeHash($b), [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'))
  [IO.File]::WriteAllBytes($f, $b + $sig + [Text.Encoding]::ASCII.GetBytes('RSHSIG01'))
}
