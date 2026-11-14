namespace PeriPulse.Devices.Logitech;

internal static class G435VoltageCurve
{
    // Approximate resting Li-Po curve documented by deddroid/logitech-g435-battery.
    private static readonly (int Millivolts, int Percent)[] Points =
    [
        (3400, 0), (3500, 5), (3550, 10), (3600, 15), (3650, 25), (3700, 35),
        (3750, 45), (3800, 55), (3850, 62), (3900, 70), (3950, 75), (4000, 80),
        (4050, 85), (4100, 90), (4150, 95), (4200, 100)
    ];

    public static int EstimatePercent(int millivolts)
    {
        if (millivolts <= Points[0].Millivolts)
            return Points[0].Percent;

        for (int index = 1; index < Points.Length; index++)
        {
            var upper = Points[index];
            if (millivolts > upper.Millivolts)
                continue;

            var lower = Points[index - 1];
            double fraction = (double)(millivolts - lower.Millivolts) / (upper.Millivolts - lower.Millivolts);
            return (int)Math.Round(lower.Percent + fraction * (upper.Percent - lower.Percent), MidpointRounding.AwayFromZero);
        }

        return Points[^1].Percent;
    }
}
