param(
    [Parameter(Mandatory)]
    [string] $SourceFile,

    [Parameter(Mandatory)]
    [string] $DestinationFile
)

$ErrorActionPreference = 'Stop'

$temporaryFile = "$DestinationFile.tmp"
try {
    $source = [System.IO.File]::OpenRead($SourceFile)
    $destination = [System.IO.File]::Create($temporaryFile)
    $compressor = [System.IO.Compression.GZipStream]::new($destination, [System.IO.Compression.CompressionLevel]::Optimal)
    $source.CopyTo($compressor)
} finally {
    if ($compressor) { $compressor.Dispose() }
    if ($destination) { $destination.Dispose() }
    if ($source) { $source.Dispose() }
}

Move-Item -LiteralPath $temporaryFile -Destination $DestinationFile -Force
