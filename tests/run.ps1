$ErrorActionPreference = 'Stop'
$src = Join-Path (Split-Path $PSScriptRoot) 'src'
$id = 'Test' + [guid]::NewGuid().ToString('N').Substring(0,10)
$dir = Join-Path ([IO.Path]::GetTempPath()) $id
New-Item -ItemType Directory -Path $dir | Out-Null
Push-Location $dir
try {
    $guard = Get-Content -LiteralPath (Join-Path $src 'Guard.cs') -Raw -Encoding UTF8
    $guard = $guard.Replace('"WMFCapabilities.exe"', ('"W' + $id + '.exe"'))
    $guard = $guard.Replace('return string.Equals(name, "AMPLibraryAgent.exe"', ('return string.Equals(name, "Parent' + $id + '.exe") || string.Equals(name, "AMPLibraryAgent.exe"'))
    if ($guard.Contains('WMFCapabilities.exe') -or !$guard.Contains("Parent$id.exe")) { throw 'Test isolation failed' }
    Set-Content -LiteralPath Guard.cs -Value $guard -Encoding UTF8
    $files = (Get-ChildItem -Path $src -Filter '*.cs' | Where-Object Name -ne 'Guard.cs').FullName
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /unsafe+ /optimize+ /codepage:65001 /main:GuardTests "/out:$id.exe" Guard.cs "$PSScriptRoot\GuardTests.cs" $files
    if ($LASTEXITCODE) { throw 'Build failed' }
    foreach ($prefix in 'Parent','Other','W') { Copy-Item "$id.exe" "$prefix$id.exe" }
    & ".\$id.exe"
    if ($LASTEXITCODE) { throw "Tests failed. See $dir" }
} finally { Pop-Location }
if ((Resolve-Path -LiteralPath $dir).Path -eq $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }

