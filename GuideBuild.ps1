# Dot-sourced after the .NET Framework references have been collected.
# The resolver can run on a compiler worker without a PowerShell runspace.
if (-not ('GuideBuildPayload' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.IO;
public static class GuideBuildPayload {
    public static Func<Stream> From(byte[] data) {
        return () => new MemoryStream(data, false);
    }
}
"@
}
$guideBytes = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'GuideDependencies\PdfReader.zip'))
$guideZip = [IO.Compression.ZipArchive]::new([IO.MemoryStream]::new($guideBytes,$false))
try {
    foreach ($part in $guideZip.Entries) {
        if (-not $part.Name.EndsWith('.dll')) { continue }
        $dll = $part.Open()
        $copy = [IO.MemoryStream]::new()
        try {
            $dll.CopyTo($copy)
            $copy.Position=0
            $reference = [Microsoft.CodeAnalysis.MetadataReference]::CreateFromStream($copy)
            # Do not inject dependency extension methods into the rest of the app.
            if ($part.Name -notlike "UglyToad*.dll") {
                $reference=$reference.WithAliases([string[]]@("PdfDependency"))
            }
            $refs += $reference
        } finally {
            $copy.Dispose()
            $dll.Dispose()
        }
    }
} finally { $guideZip.Dispose() }
$guideResources = [Microsoft.CodeAnalysis.ResourceDescription[]]@(
    [Microsoft.CodeAnalysis.ResourceDescription]::new(
        'Guide.PdfReader.zip',[GuideBuildPayload]::From($guideBytes),$true
    )
)



