using System;
using System.Globalization;
using System.IO;
using Neuralife.Validation;

// Standalone tests of the same input reader that is compiled in the Editor.
internal static class PinchProbe
{
    static void Expect(bool valid)
    {
        if (!valid) throw new InvalidDataException("Invalid drive or contact mapping.");
    }

    public static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        byte[] raw = File.ReadAllBytes("drive.csv");
        var data = PinchDrive.Read(raw);
        using (var output = new StreamWriter("roundtrip.csv"))
        {
            foreach (var sample in data)
                output.WriteLine(FormattableString.Invariant($"{sample.Time:R},{sample.Outward:R},{sample.Up:R}"));
        }
        Expect(data.Length == 1200);
        Expect(data[200].Outward == -.004 && data[600].Up == .035);
        Expect(data[1000].Outward == 0 && data[1199].Time == 1.199);
        var point = PinchDrive.Canonical(1, -2, 3);
        Expect(point[0] == 1 && point[1] == 3 && point[2] == -2);
        int mask = PinchDrive.IdentifyPad(10, 12, 10, 11, 12);
        Expect(mask == 2);
        mask |= PinchDrive.IdentifyPad(12, 10, 10, 11, 12);
        Expect(mask == 2);
        mask |= PinchDrive.IdentifyPad(11, 10, 10, 11, 12);
        Expect(mask == 3);
        Expect(PinchDrive.IdentifyPad(11, 12, 10, 11, 12) == 0);
        Expect(PinchDrive.IdentifyPad(10, 13, 10, 11, 12) == 0);
        raw[200] ^= 1;
        try { PinchDrive.Read(raw); }
        catch (InvalidDataException) { return; }
        throw new Exception("Altered command was accepted");
    }
}
