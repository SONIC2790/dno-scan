param([string]$Nfpm = "nfpm")
$ErrorActionPreference = "Stop"
$previousVersion = $env:SCAN_VERSION
Push-Location $PSScriptRoot
try {
    $tool = (Get-Command $Nfpm -CommandType Application).Source
    $project = "../../src/DNO.Scan.App/DNO.Scan.App.csproj"
    $env:SCAN_VERSION = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version
    $target = "../Output/dno-scan-$env:SCAN_VERSION-3.x86_64.rpm"
    New-Item -ItemType Directory -Force ../Output | Out-Null
    dotnet publish $project -c Release -r linux-x64 --self-contained true `
        -p:PublishSingleFile=false -o build/publish
    if ($LASTEXITCODE) { throw "dotnet publish failed" }
    $base = Get-Content nfpm.yaml -Raw
    $header = $base.Split([string[]]@("contents:"), [StringSplitOptions]::None)[0]
    $static = $base.Substring($base.IndexOf("  - src: /usr/lib/dno-scan/DNO.Scan.App"))
    $root = (Resolve-Path build/publish).Path
    $entries = foreach ($file in Get-ChildItem $root -File -Recurse) {
        $rel = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
        if ($file.Extension -eq '.pdb' -or $file.Name -eq 'NAPS2.Worker.exe' -or ($rel.StartsWith('_') -and !$rel.StartsWith('_linux/'))) { continue }
        $mode = if ($rel -in @('DNO.Scan.App', '_linux/tesseract')) { '0755' } else { '0644' }
        [string]::Join([Environment]::NewLine,@(('  - src: "build/publish/{0}"' -f $rel), ('    dst: "/usr/lib/dno-scan/{0}"' -f $rel), '    file_info:', ('      mode: {0}' -f $mode), ''))
    }
    $generated = Join-Path (Resolve-Path build) 'nfpm.generated.yaml'
    [IO.File]::WriteAllText($generated, $header + "contents:" + [Environment]::NewLine + ($entries -join '') + $static)
    & $tool package --packager rpm --config $generated --target $target
    if ($LASTEXITCODE) { throw "nFPM failed" }
    Get-Item $target
}
finally {
    $env:SCAN_VERSION = $previousVersion
    Pop-Location
}
