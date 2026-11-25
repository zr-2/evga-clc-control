namespace EVGACLCControl.Core.Models;

public enum TemperatureUnit { Celsius, Fahrenheit }

public static class TemperatureUnits
{
    public static string Symbol(this TemperatureUnit unit) =>
        unit == TemperatureUnit.Fahrenheit ? "°F" : "°C";

    public static double ToDisplay(this TemperatureUnit unit, double celsius) =>
        unit == TemperatureUnit.Fahrenheit ? celsius * 9 / 5 + 32 : celsius;

    public static double ToCelsius(this TemperatureUnit unit, double value) =>
        unit == TemperatureUnit.Fahrenheit ? (value - 32) * 5 / 9 : value;

    public static int WholeCelsius(this TemperatureUnit unit, double value) =>
        (int)Math.Round(unit.ToCelsius(value), MidpointRounding.AwayFromZero);

    public static string Format(this TemperatureUnit unit, double celsius, string format = "0.#") =>
        $"{unit.ToDisplay(celsius).ToString(format)} {unit.Symbol()}";

    public static double DisplayStep(this TemperatureUnit unit, double celsiusDegrees = 1) =>
        unit == TemperatureUnit.Fahrenheit ? celsiusDegrees * 9 / 5 : celsiusDegrees;
}
