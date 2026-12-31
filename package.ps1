$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet restore ChatVeil/ChatVeil.csproj --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Locked restore failed' }
    dotnet build ChatVeil/ChatVeil.csproj --no-restore -c Release --no-incremental -warnaserror
    if ($LASTEXITCODE -ne 0) { throw 'Release build failed' }
    dotnet run --project Tests/Tests.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }

    $build = Join-Path $PSScriptRoot 'ChatVeil/bin/Release'
    $manifest = Get-Content -LiteralPath (Join-Path $build 'ChatVeil.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $source = Get-Content ChatVeil/ChatVeil.json -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($field in 'InternalName', 'AssemblyVersion', 'Punchline', 'Description') {
        if (!$source.$field -or $manifest.$field -cne $source.$field) { throw "Listing mismatch: $field" }
    }
    $version = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $build 'ChatVeil.dll')).Version.ToString()
    if ($manifest.AssemblyVersion -ne $version -or $manifest.Author -ne 'Roxyz0501' -or
        $manifest.InternalName -ne 'ChatVeil' -or $manifest.DalamudApiLevel -ne 15 -or
        $manifest.RepoUrl -ne 'https://github.com/Roxyz0501/ChatVeil' -or
        $manifest.IconUrl -ne 'https://raw.githubusercontent.com/Roxyz0501/ChatVeil/main/ChatVeil/images/icon.png' -or
        $manifest.LoadRequiredState -ne 1 -or !$manifest.LoadSync) { throw 'Manifest mismatch' }
    $files = @('ChatVeil.dll', 'ChatVeil.json', 'LICENSE', 'images/icon.png')
    $out = New-Item -ItemType Directory -Force -Path (Join-Path $PSScriptRoot 'artifacts')
    $path = Join-Path $out.FullName ("ChatVeil-" + $version + ".zip")
    $pending = Join-Path $out.FullName ([Guid]::NewGuid().ToString('N') + '.zip')
    $zip = [IO.Compression.ZipFile]::Open($pending,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $files) {
            $entry = $zip.CreateEntry($name)
            $entry.LastWriteTime = [DateTimeOffset]::new(2026,12,12,0,0,0,[TimeSpan]::Zero)
            $stream = $entry.Open()
            try { $stream.Write([IO.File]::ReadAllBytes((Join-Path $build $name))) }
            finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
    $zip = [IO.Compression.ZipFile]::OpenRead($pending)
    try {
        if ($zip.Entries.Count -ne $files.Length) { throw 'Unexpected ZIP content' }
        foreach ($name in $files) {
            $entry = $zip.GetEntry($name)
            $fromZip = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $fromZip -Algorithm SHA256).Hash }
            finally { $fromZip.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $build $name) -Algorithm SHA256).Hash) {
                throw "Package checksum mismatch for $name"
            }
        }
    } finally { $zip.Dispose() }
    Move-Item -LiteralPath $pending -Destination $path -Force
    Get-Item -LiteralPath $path | Select-Object Name, Length | Format-List
    Get-FileHash -LiteralPath $path -Algorithm SHA256 | Format-List
} finally { Pop-Location }
