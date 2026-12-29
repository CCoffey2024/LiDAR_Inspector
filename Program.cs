using System.Linq;
using System;
using System.IO;

public static class Inspector
{
    public static int Main(string[] args)
    {
        Console.WriteLine("BlueLens Analytics");
        Console.WriteLine("LiDAR Metadata Inspector v0.4");
        Console.WriteLine("------------------------------");

        bool export = args.Length == 3 && args[1] == "--csv"
            && args[2].EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(args[0]);
        if (args.Length != 1 && !export)
        {
            Console.Error.WriteLine("Usage: dotnet run -- <file or folder> [--csv new-file.csv] (folder only)");
            return 2;
        }

        try
        {
            if (Directory.Exists(args[0]))
                return InspectDirectory(args[0], export ? args[2] : null);

            InspectFile(args[0], true);
            return 0;
        }
        catch (Exception ex) when (IsInputError(ex))
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    static bool IsInputError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException;

    static int InspectDirectory(string folder, string output)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var paths = Directory.GetFiles(folder)
            .Where(p => Path.GetExtension(p).ToLowerInvariant() is ".las" or ".laz")
            .OrderBy(p => p).ToArray();
        Console.WriteLine($"Files discovered: {paths.Length}");
        if (paths.Length == 0)
        {
            Console.Error.WriteLine("No LAS or LAZ files in this folder.");
            return 1;
        }

        var rows = new System.Collections.Generic.List<Tile>();
        int failed = 0, index = 0;
        ulong points = 0;
        double area = 0, low = double.PositiveInfinity, high = double.NegativeInfinity;
        foreach (var path in paths)
        {
            Console.Write($"[{++index}/{paths.Length}] {Path.GetFileName(path)} ");
            try
            {
                var tile = InspectFile(path, false);
                if (output != null) rows.Add(tile);
                points += tile.Count;
                area += tile.Area;
                low = Math.Min(low, tile.MinZ);
                high = Math.Max(high, tile.MaxZ);
                Console.WriteLine($"{tile.Count:N0} pts");
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                failed++;
                Console.WriteLine($"Failed: {ex.Message}");
            }
        }

        Console.WriteLine($"\nInspected: {index - failed} | Failed: {failed} | Time: {timer.Elapsed.TotalSeconds:F2} s");
        if (index > failed)
        {
            Console.WriteLine($"Total points: {points:N0}");
            Console.WriteLine($"Summed bounding boxes: {area:N2} m² (assumes metric coordinates)");
            Console.WriteLine($"Elevation: {low:N2} to {high:N2} m");
            if (area > 0) Console.WriteLine($"Overall density: {points / area:N2} pts/m²");
        }
        if (output != null && rows.Count > 0)
            WriteCsv(output, rows);
        return failed == 0 ? 0 : 1;
    }

    record Tile(string Name, long Bytes, string Version, bool Compressed, int Format,
        ushort RecordBytes, uint Vlrs, ulong Count, string SystemId, string Software,
        ushort Year, ushort Day, double MinX, double MaxX, double MinY, double MaxY,
        double MinZ, double MaxZ, double Width, double Height, double Area, double Relief);

    static string CsvText(string value)
    {
        // Guard text fields against spreadsheet formulas and escape embedded quotes.
        if (value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@')
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    static void WriteCsv(string output, System.Collections.Generic.List<Tile> rows)
    {
        // CreateNew protects existing inventories from accidental replacement.
        using (var writer = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write)))
        {
            writer.WriteLine("FileName,FileBytes,LasVersion,Compressed,PointFormat,RecordBytes,VlrCount,PointCount,SystemId,Software,CreationYear,CreationDay,MinX,MaxX,MinY,MaxY,MinZ,MaxZ,Width_m,Height_m,BoxArea_m2,VerticalRange_m,Density_pts_m2");
            foreach (var t in rows)
            {
                double? density = t.Area > 0 ? t.Count / t.Area : null;
                writer.WriteLine(FormattableString.Invariant(
                    $"{CsvText(t.Name)},{t.Bytes},{t.Version},{t.Compressed},{t.Format},{t.RecordBytes},{t.Vlrs},{t.Count},{CsvText(t.SystemId)},{CsvText(t.Software)},{t.Year},{t.Day},{t.MinX},{t.MaxX},{t.MinY},{t.MaxY},{t.MinZ},{t.MaxZ},{t.Width:G15},{t.Height:G15},{t.Area:G15},{t.Relief:G15},{density:G15}"));
            }
        }
        Console.WriteLine($"CSV: {Path.GetFullPath(output)} ({rows.Count} rows)");
    }

    static Tile InspectFile(string path, bool verbose)
    {
        using var file = File.OpenRead(path);
        using var reader = new BinaryReader(file);
        if (reader.ReadUInt32() != 0x4653414C)
            throw new InvalidDataException("Missing LASF signature.");

        // LAS offsets are zero-based. BinaryReader reads little-endian values.
        file.Position = 24;
        var major = reader.ReadByte();
        var minor = reader.ReadByte();

        // Extract LAS file provenance
        file.Position = 26;

        var systemId = System.Text.Encoding.ASCII
            .GetString(reader.ReadBytes(32))
            .TrimEnd('\0', ' ');

        var software = System.Text.Encoding.ASCII
            .GetString(reader.ReadBytes(32))
            .TrimEnd('\0', ' ');

        var creationDay = reader.ReadUInt16();
        var creationYear = reader.ReadUInt16();

        if (verbose) Console.WriteLine($"System ID: {systemId}");
        if (verbose) Console.WriteLine($"Generating software: {software}");
        if (verbose) Console.WriteLine($"Creation year: {creationYear}");
        if (verbose) Console.WriteLine($"Creation day: {creationDay}");

        if (major != 1 || minor > 4)
            throw new InvalidDataException("Expected LAS 1.0 through 1.4.");

        file.Position = 94;
        var headerSize = reader.ReadUInt16();
        var pointOffset = reader.ReadUInt32();
        var vlrs = reader.ReadUInt32();
        var flags = reader.ReadByte();
        var format = flags & 63;
        var compressed = (flags & 128) != 0;
        var recordSize = reader.ReadUInt16();
        ulong count = reader.ReadUInt32();
        int minimum = minor == 4 ? 375 : minor == 3 ? 235 : 227;
        if (headerSize < minimum || pointOffset < headerSize || pointOffset > file.Length)
            throw new InvalidDataException("Invalid header size or point offset.");

        // LAS 1.4 adds a 64-bit point count.
        if (minor == 4)
        {
            file.Position = 247;
            var extended = reader.ReadUInt64();
            if (extended != 0 || format >= 6) count = extended;
        }
        if (!compressed && (recordSize == 0 || count > (ulong)(file.Length - pointOffset) / recordSize))
            throw new InvalidDataException("Point data appears truncated.");

        if (verbose) Console.WriteLine($"{Path.GetFileName(path)} | LAS {major}.{minor} | Compressed: {compressed}");
        if (verbose) Console.WriteLine($"Points: {count:N0} | Format: {format} | Bytes/point: {recordSize} | VLRs: {vlrs}");

        // Bounds are already scaled. LAS stores the maximum first.
        // Read spatial bounding box
        file.Position = 179;

        double maxX = reader.ReadDouble();
        double minX = reader.ReadDouble();

        double maxY = reader.ReadDouble();
        double minY = reader.ReadDouble();

        double maxZ = reader.ReadDouble();
        double minZ = reader.ReadDouble();

        // Calculate spatial statistics
        double width = maxX - minX;
        double height = maxY - minY;
        double relief = maxZ - minZ;
        double area = width * height;

        var tile = new Tile(Path.GetFileName(path), file.Length, $"{major}.{minor}", compressed,
            format, recordSize, vlrs, count, systemId, software, creationYear, creationDay,
            minX, maxX, minY, maxY, minZ, maxZ, width, height, area, relief);
        if (!verbose) return tile;
        Console.WriteLine();
        Console.WriteLine("Spatial Statistics");
        Console.WriteLine("------------------------------");
        Console.WriteLine($"Width:          {width:N2} m");
        Console.WriteLine($"Height:         {height:N2} m");
        Console.WriteLine($"Area:           {area:N2} m²");
        Console.WriteLine($"Min elevation:  {minZ:N2} m");
        Console.WriteLine($"Max elevation:  {maxZ:N2} m");
        Console.WriteLine($"Vertical range: {relief:N2} m");

        if (area > 0)
        {
            double density = count / area;
            Console.WriteLine($"Point density:  {density:N2} pts/m²");
        }
        return tile;
    }
}
