# Build locally with Windows' built-in .NET Framework 4 compiler (no external dependencies).
$ErrorActionPreference = 'Stop'
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out = Join-Path $PSScriptRoot 'dist'
[void][IO.Directory]::CreateDirectory($out)
Push-Location $PSScriptRoot
try {
    $flags = @('/nologo', '/warnaserror', '/optimize+', '/platform:x64', '/r:System.Management.dll', '/r:System.Web.Extensions.dll')
    & $compiler @flags "/out:$out\Checks.exe" Renderer.cs Cycle.cs Hotkeys.cs Settings.cs Checks.cs
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    & "$out\Checks.exe"
    if ($LASTEXITCODE) { throw 'Checks failed' }
    foreach ($type in 'exe', 'winexe') {
        $name = if ($type -eq 'exe') { 'Trial' } else { 'WhisperIdle' }
        & $compiler @flags "/target:$type" "/out:$out\$name.exe" /win32icon:WhisperIdle.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll Renderer.cs Cycle.cs Hotkeys.cs Settings.cs Tray.cs
        if ($LASTEXITCODE) { throw 'Build failed' }
    }
    if (Get-Process -Name Superwhisper -ErrorAction SilentlyContinue) {
        & "$out\Trial.exe" --check
        if ($LASTEXITCODE) { throw 'Target discovery failed' }
    } else {
        Write-Host 'Superwhisper is not running; skipped live target check.'
    }
} finally {
    Pop-Location
}
