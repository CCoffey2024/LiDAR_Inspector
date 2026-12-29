# LiDAR Inspector

**BlueLens Analytics · v0.4.0 · C# / .NET 10**

Inspect a LAS, LAZ or COPC LAZ tile, or build a CSV inventory of a directory. The reader seeks directly to fields in the LAS public header. It never decompresses the point records, so you can check tile coverage and reported elevation ranges before starting a larger processing job.

## Quick start

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10). The application uses only the .NET standard libraries.

```powershell
git clone https://github.com/CCoffey2024/LiDAR_Inspector.git
Set-Location LiDAR_Inspector
dotnet build
```

To try the application without any point clouds, run the smoke test from the project root in PowerShell 7. It generates a temporary three-point tile, checks the CSV, and deliberately introduces an invalid file to test error handling.

```powershell
pwsh -File ./tests/Smoke.ps1
```

## Inspect your data

Replace the example paths with your own.

```powershell
# Show provenance, point format, counts and spatial statistics
dotnet run -- "D:\tiles\example.copc.laz"

# Scan the immediate directory and print a summary
dotnet run -- "D:\tiles"

# Write one row per successfully inspected tile
dotnet run -- "D:\tiles" --csv inventory.csv
```

Choose a new CSV filename for each export. Existing files are protected. The destination directory must exist. A folder scan includes .las and .laz files, including .copc.laz, and skips subdirectories.

## Reading the inventory

| Fields | Interpretation |
| --- | --- |
| FileName, FileBytes | Name within the scanned folder and size on disk |
| LasVersion, Compressed, PointFormat, RecordBytes, VlrCount | LAS encoding and variable-length record count |
| PointCount | Header count, using the extended LAS 1.4 field when applicable |
| SystemId, Software, CreationYear, CreationDay | Header provenance and day of year. File creation may differ from acquisition. |
| MinX, MaxX, MinY, MaxY, MinZ, MaxZ | Header bounds in source coordinates |
| Width_m, Height_m, BoxArea_m2, VerticalRange_m | Axis spans, XY rectangular area and Z span |
| Density_pts_m2 | All reported points divided by XY box area. Blank for zero area. |

**Units matter.** Metric labels assume projected coordinates and elevations in metres. The inspector does not read the CRS or convert units. Scan collections with consistent units and vertical datums together.

Summed bounding boxes can double-count overlaps. Collection density divides total points by summed box area. Neither measure accounts for gaps inside a tile. Elevation extrema include any noise reflected in the header.

Find the five lowest reported elevations in PowerShell:

```powershell
Import-Csv inventory.csv |
    Sort-Object { [double]$_.MinZ } |
    Select-Object -First 5 FileName, MinZ, MaxZ, PointCount
```

## Limits and exit codes

Supports LAS 1.0–1.4 public headers. COPC files use the same header path. The reader does not traverse the COPC hierarchy, validate compressed payloads, classify returns or verify header claims against points.

| Code | Meaning |
| --- | --- |
| 0 | All requested inspections succeeded |
| 1 | Input or output error, empty scan, or one or more failed tiles |
| 2 | Invalid command arguments |

A failed tile is logged and the scan continues. A partial CSV contains successful rows only. If all tiles fail, no CSV is created.

## Code guide

Start in [Program.cs](Program.cs). `Main` routes the command, `InspectFile` reads a header into a `Tile` record, `InspectDirectory` aggregates results, and `WriteCsv` writes culture-independent numeric fields. [Smoke.ps1](tests/Smoke.ps1) shows how to build a minimal test fixture from bytes.

Keep real point clouds and generated inventories outside version control. For contributions, include a synthetic regression case and run the smoke test before submitting changes.
