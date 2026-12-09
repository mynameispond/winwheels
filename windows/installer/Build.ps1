param(
    [string] $InnoCompiler = 'ISCC.exe',
    [string] $Dotnet = 'dotnet.exe'
)

$ErrorActionPreference = 'Stop'
$compiler = (Get-Command -Name $InnoCompiler -CommandType Application).Source
$sdk = (Get-Command -Name $Dotnet -CommandType Application).Source
$project = Join-Path $PSScriptRoot '../app/MouseWheels.csproj'
$installer = Join-Path $PSScriptRoot 'MouseWheels.iss'
$tempRoot = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) '.'))
$payload = Join-Path $tempRoot ('MouseWheelsPublish-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $payload | Out-Null

try {
    & $sdk publish $project -c Release -r win-x64 --self-contained true '-p:DebugType=none' -o $payload
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

    & $compiler --quiet-progress "--define=PublishDir=$payload" $installer
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE." }
}
finally {
    $target = Get-Item -LiteralPath $payload
    if ($target.FullName -ne $payload -or $target.Parent.FullName -ne $tempRoot -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'The temporary publish directory does not match the build path.'
    }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
