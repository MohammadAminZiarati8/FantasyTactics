# Local experiment on Windows. Does not launch Unity or restore any packages.
param(
    [string] $EditorData = 'C:\Program Files\Unity\Hub\Editor\6000.3.23f1\Editor\Data'
)
$ErrorActionPreference = 'Stop'
$unityHost = Join-Path $EditorData 'NetCoreRuntime\dotnet.exe'
$compiler = Join-Path $EditorData 'DotNetSdkRoslyn\csc.dll'
$reference = Join-Path $EditorData 'NetStandard\ref\2.1.0\netstandard.dll'
$mono = Join-Path $EditorData 'MonoBleedingEdge\bin\mono.exe'
$source = Join-Path $PSScriptRoot 'Probe.cs.txt'
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ('ft218-' + [guid]::NewGuid().ToString('N')))
$binary = Join-Path $work.FullName 'Probe.exe'
$runtime = Join-Path $work.FullName 'Probe.runtimeconfig.json'
try {
    & $unityHost $compiler -nologo -noconfig -nostdlib -langversion:9.0 -optimize+ "-r:$reference" "-out:$binary" $source
    if ($LASTEXITCODE -ne 0) { throw 'Unity Roslyn failed' }
    Set-Content -LiteralPath $runtime -Encoding Ascii -Value '{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}'
    Write-Output 'Unity Mono'
    & $mono $binary
    if ($LASTEXITCODE -ne 0) { throw 'Unity Mono failed' }
    Write-Output '.NET 10'
    & dotnet $binary
    if ($LASTEXITCODE -ne 0) { throw '.NET failed' }
    Write-Output 'JavaScript (Node)'
    $scriptText = @'
const product = 57 * (1 - 0.1)
const difference = 57 - 57 * 0.1
console.log("double product=" + product + " admits=" + (51.3 >= product))
console.log("double subtraction=" + difference + " admits=" + (51.3 >= difference))
const ids = JSON.parse('[9007199254740992,9007199254740993]')
const texts = JSON.parse('["9007199254740992","9007199254740993"]')
console.log('numeric IDs collide=' + (ids[0] === ids[1]) + ' text IDs collide=' + (texts[0] === texts[1]))
if (texts[0] === texts[1] || [512,513,514].map(v => v*100 >= 570*90).join() !== 'false,true,true') process.exit(1)
console.log("exact below/on/above=PASS")
'@
    $scriptText | & node -
    if ($LASTEXITCODE -ne 0) { throw 'Node failed' }
}
finally {
    foreach ($file in @($binary, $runtime)) {
        if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file }
    }
    [System.IO.Directory]::Delete($work.FullName, $false)
}
