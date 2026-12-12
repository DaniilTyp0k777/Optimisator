$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    dotnet restore NexusOptimizer.slnx
    if ($LASTEXITCODE) { throw "Restore failed" }
    dotnet build NexusOptimizer.slnx -c Release --no-restore
    if ($LASTEXITCODE) { throw "Build failed" }
    dotnet test NexusOptimizer.slnx -c Release --no-build
    if ($LASTEXITCODE) { throw "Tests failed" }

    $target = Join-Path $PWD 'artifacts'
    $stage = Join-Path $target ([Guid]::NewGuid().ToString())
    $folder = Join-Path $stage 'NexusOptimizer'
    $file = 'NexusOptimizer-Windows-x64.zip'
    dotnet publish src/NexusOptimizer.csproj -c Release -r win-x64 --self-contained true -o $folder
    if ($LASTEXITCODE) { throw "Publish failed" }
    Copy-Item README.md,docs $folder -Recurse
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = Join-Path $target $file
    $temporary = "$stage.zip"
    $writer = [IO.Compression.ZipFile]::Open($temporary, 'Create')
    try {
        foreach ($source in Get-ChildItem -LiteralPath $stage -File -Recurse) {
            $entry = $source.FullName.Substring($stage.Length + 1).Replace('\','/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($writer, $source.FullName, $entry)
        }
    } finally {
        $writer.Dispose()
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($temporary)
    try {
        foreach ($expected in 'NexusOptimizer.exe','coreclr.dll','PresentationFramework.dll','README.md') {
            if (!$archive.GetEntry("NexusOptimizer/$expected")) { throw "Missing $expected" }
        }
    } finally {
        $archive.Dispose()
    }
    Move-Item $temporary $zip -Force
    Remove-Item -LiteralPath $stage -Force -Recurse
    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash
    Set-Content "$zip.sha256" "$hash  $file" -Encoding ASCII
    Write-Output "$hash  $zip"
} finally {
    Pop-Location
}
