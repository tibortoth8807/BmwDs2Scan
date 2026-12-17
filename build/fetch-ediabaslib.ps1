# Clones EdiabasLib (GPL-3.0, https://github.com/uholeschak/ediabaslib) at the version this project was written against.
$ErrorActionPreference = 'Stop'
$commit = '4c2666a82360e8ded0a2489a820a2b04fc660693'
$dir = Join-Path $PSScriptRoot '..\external\ediabaslib'
if (-not (Test-Path (Join-Path $dir '.git'))) {
    git clone --filter=blob:none https://github.com/uholeschak/ediabaslib.git $dir
}
git -C $dir fetch --depth 1 origin $commit
git -C $dir checkout --quiet $commit
Write-Host "EdiabasLib $commit in $dir"
