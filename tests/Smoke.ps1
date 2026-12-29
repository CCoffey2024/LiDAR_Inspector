$ErrorActionPreference = 'Stop'
$dir = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $dir | Out-Null
$tile = Join-Path $dir 'sample,01.las'
$csv = Join-Path $dir 'inventory.csv'
$bad = Join-Path $dir 'invalid.laz'
try {
    # Three point records with 0.01-unit scales and a 20 x 15 bounding box.
    $bytes = [byte[]]::new(287)
    function Set-Field($offset, $value) {
        [BitConverter]::GetBytes($value).CopyTo($bytes, $offset)
    }
    Set-Field 0 0x4653414C
    $bytes[24] = 1
    $bytes[25] = 2
    $bytes[94] = 227
    Set-Field 96 227
    $bytes[105] = 20
    $bytes[107] = 3
    $bytes[111] = 3
    foreach ($i in 0..2) {
        Set-Field (131+8*$i) 0.01
        Set-Field (179+16*$i) ([double](20-5*$i))
        foreach ($j in 0..2) {
            Set-Field (227+20*$j+4*$i) ((1000-250*$i)*$j)
            $bytes[241+20*$j] = 9
        }
    }
    [IO.File]::WriteAllBytes($tile, $bytes)
    dotnet run --no-build -- $tile
    if ($LASTEXITCODE -ne 0) { throw 'Single tile failed' }
    dotnet run --no-build -- $dir --csv $csv
    if ($LASTEXITCODE -ne 0) { throw 'Export failed' }
    $rows = @(Import-Csv $csv)
    if ($rows.Count -ne 1 -or $rows[0].FileName -ne 'sample,01.las' -or
        $rows[0].PointCount -ne '3' -or $rows[0].BoxArea_m2 -ne '300' -or
        $rows[0].Density_pts_m2 -ne '0.01') { throw 'Incorrect inventory' }
    [IO.File]::WriteAllText($bad, 'invalid')
    dotnet run --no-build -- $dir
    if ($LASTEXITCODE -ne 1) { throw 'Expected partial scan failure' }
    Write-Host 'Smoke tests passed'
}
finally {
    foreach ($file in @($tile, $csv, $bad)) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    [IO.Directory]::Delete($dir)
}
