using MessageReader.Core;

internal static class SignalFilterTests
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool pass, string text) { checks++; if (!pass) throw new Exception("Signal filter: " + text); }
        var voltage = new SignalSeries { Key = "1:100:False:PackVoltage", Name = "PackVoltage", Message = "BatteryStatus", Channel = 1, Unit = "V" };
        var current = new SignalSeries { Key = "2:100:False:PackCurrent", Name = "PackCurrent", Message = "BatteryStatus", Channel = 2, Unit = "A" };
        var temperature = new SignalSeries { Key = "1:200:False:温度", Name = "电池温度", Message = "热管理", Channel = 1, Unit = "degC" };
        Check(!SignalFilterCriteria.Empty.IsActive && SignalFilterCriteria.Empty.Matches(voltage, false), "empty filter matches all");
        Check(!new SignalFilterCriteria("  ", " \t ", null, " ").IsActive, "whitespace criteria inactive");
        Check(new SignalFilterCriteria(Name: "voltage").Matches(voltage, false), "case insensitive substring");
        Check(!new SignalFilterCriteria(Name: "voltage").Matches(current, true), "nonmatching name");
        Check(new SignalFilterCriteria(Name: "Pack*").Matches(voltage, false), "star wildcard");
        Check(new SignalFilterCriteria(Name: "p?ckvoltage").Matches(voltage, false), "question wildcard and case");
        Check(!new SignalFilterCriteria(Name: "Volt*").Matches(voltage, false), "wildcard pattern applies to entire name");
        Check(new SignalFilterCriteria(Name: "SOC, Voltage").Matches(voltage, false), "comma-separated alternatives");
        Check(new SignalFilterCriteria(Name: "SOC；温度").Matches(temperature, false), "CJK separators and names");
        Check(new SignalFilterCriteria(Message: "battery", Unit: "v", Channel: 1).Matches(voltage, false), "combined message unit channel");
        Check(!new SignalFilterCriteria(Message: "Battery", Unit: "A", Channel: 1).Matches(voltage, true), "fields use AND");
        Check(new SignalFilterCriteria(Channel: 2).Matches(current, false), "channel inclusion");
        Check(!new SignalFilterCriteria(Channel: 2).Matches(voltage, false), "channel exclusion");
        Check(new SignalFilterCriteria(Unit: "deg*").Matches(temperature, true), "unit wildcard");
        Check(new SignalFilterCriteria(Message: "热管理").Matches(temperature, true), "CJK message");
        Check(new SignalFilterCriteria(SelectedOnly: true).Matches(voltage, true), "selected-only includes checked signal");
        Check(!new SignalFilterCriteria(SelectedOnly: true).Matches(voltage, false), "selected-only excludes unchecked signal");
        Check(!new SignalFilterCriteria(Name: "Current", SelectedOnly: true).Matches(voltage, true), "selection does not override other criteria");
        Check(new SignalFilterCriteria(Name: " , ; Pack* , ").Matches(voltage, false), "empty alternatives ignored");
        Check(!new SignalFilterCriteria(Name: ", ;").Matches(voltage, true), "separator-only expression matches nothing");
        Check(voltage.Name == "PackVoltage" && voltage.Samples.Count == 0, "filtering leaves signal data intact");
        return checks;
    }
}
