using System.Globalization;

namespace ASTROLoger.NINA.Connector.Events;

public static class CoordinateFormatter
{
    // ASTROLoger stores observing-site coordinates as decimal degrees.
    public static double? RoundLatitude(double? degrees) => RoundDegrees(degrees, -90, 90);

    public static double? RoundLongitude(double? degrees) => RoundDegrees(degrees, -180, 180);

    private static double? RoundDegrees(double? degrees, double minimum, double maximum)
    {
        if (degrees is not { } value || !double.IsFinite(value) || value < minimum || value > maximum)
            return null;

        var rounded = Math.Round(value, 6, MidpointRounding.AwayFromZero);
        return rounded == 0 ? 0 : rounded;
    }

    // ASTROLoger accepts three whitespace-separated values with fractional seconds.
    public static string? FormatRa(double? hours)
    {
        if (hours is not { } value || !double.IsFinite(value) || value is < 0 or > 24)
            return null;

        const int tenthsPerDay = 24 * 60 * 60 * 10;
        var tenths = (int)Math.Round(value * 60 * 60 * 10, MidpointRounding.AwayFromZero) % tenthsPerDay;
        var h = tenths / 36000;
        var m = tenths / 600 % 60;
        var s = tenths % 600 / 10.0;
        return string.Format(CultureInfo.InvariantCulture, "{0:00} {1:00} {2:00.0}", h, m, s);
    }

    public static string? FormatDec(double? degrees)
    {
        if (degrees is not { } value || !double.IsFinite(value) || value is < -90 or > 90)
            return null;

        var tenths = (int)Math.Round(Math.Abs(value) * 60 * 60 * 10, MidpointRounding.AwayFromZero);
        var sign = value < 0 && tenths > 0 ? "-" : "";
        var d = tenths / 36000;
        var m = tenths / 600 % 60;
        var s = tenths % 600 / 10.0;
        return sign + string.Format(CultureInfo.InvariantCulture, "{0:00} {1:00} {2:00.0}", d, m, s);
    }
}
