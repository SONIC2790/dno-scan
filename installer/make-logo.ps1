# Convert the approved master logo.png into the multi-size Windows icon.
# Prerequisite: Python with Pillow. The PNG is the canonical artwork.
$ErrorActionPreference = 'Stop'
python -c "from PIL import Image; from pathlib import Path; import sys; p=Path(sys.argv[1]); Image.open(p/'logo.png').convert('RGBA').save(p/'logo.ico',sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])" $PSScriptRoot
if ($LASTEXITCODE) { throw 'ICO conversion failed' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'logo.png') -Destination (Join-Path $PSScriptRoot '..\src\DNO.Scan.App\Assets\logo.png') -Force