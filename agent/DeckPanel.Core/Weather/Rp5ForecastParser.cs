using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace DeckPanel.Core.Weather;

/// <summary>Reads the metric hourly forecast table; observation widgets and daily extrema are excluded.</summary>
public static class Rp5ForecastParser
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly string[] Months = ["января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября", "ноября", "декабря"];
    private static bool HasClass(HtmlNode node, string name) => node.GetAttributeValue("class", "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(name);
    private static string Text(HtmlNode node) => Regex.Replace(WebUtility.HtmlDecode(node.InnerText), @"\s+", "", RegexOptions.None, RegexTimeout).Replace('−', '-').Replace(',', '.');
    private static double? Number(HtmlNode? node) => node is not null && double.TryParse(Text(node), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;
    private static HtmlNode? Unit(HtmlNode cell, string name) => cell.Descendants().FirstOrDefault(n => HasClass(n, name));
    private static HtmlNode[] Cells(HtmlNode row) => row.ChildNodes.Where(n => n.Name == "td" || n.Name == "th").ToArray();
    private static Match Match(string input, string pattern) => Regex.Match(input, pattern, RegexOptions.IgnoreCase, RegexTimeout);

    public static WeatherReading? Parse(string html, DateTimeOffset now, string sourceUrl)
    {
        if (html.Length > 2_000_000) return null;
        var document = new HtmlDocument(); document.LoadHtml(html);
        var table = document.GetElementbyId("forecastTable_1_3");
        if (table is null) return null; // Never substitute the six-hour/day summary.
        var offsetMatch = Match(html, @"\bgmtAdd\s*=\s*(-?\d+)\s*;");
        var generatedMatch = Match(html, @"\bDphp\s*=\s*(\d+)\s*;");
        if (!long.TryParse(offsetMatch.Groups[1].Value, out var offsetMs) || offsetMs is < -50400000 or > 50400000 || offsetMs % 60000 != 0 ||
            !long.TryParse(generatedMatch.Groups[1].Value, out var generatedSeconds)) return null;
        DateTimeOffset generated;
        try { generated = DateTimeOffset.FromUnixTimeSeconds(generatedSeconds).ToOffset(TimeSpan.FromMilliseconds(offsetMs)); }
        catch (ArgumentOutOfRangeException) { return null; }
        var local = now.ToOffset(generated.Offset);
        var rows = table.Descendants("tr").ToArray();
        var dates = rows.FirstOrDefault(r => HasClass(r, "forecastDate"));
        var times = rows.FirstOrDefault(r => HasClass(r, "forecastTime"));
        if (dates is null || times is null) return null;
        var calendar = new List<DateTimeOffset>();
        var year = generated.Year; var previousMonth = 0;
        foreach (var cell in Cells(dates))
        {
            var label = Match(WebUtility.HtmlDecode(cell.InnerText), @"\b(\d{1,2})\s+(" + string.Join('|', Months) + @")\b");
            if (!label.Success || !int.TryParse(cell.GetAttributeValue("colspan", "1"), out var count) || count is < 1 or > 48) return null;
            var month = Array.IndexOf(Months, label.Groups[2].Value.ToLowerInvariant()) + 1;
            if ((previousMonth == 12 || previousMonth == 0 && generated.Month == 12) && month == 1) year++;
            previousMonth = month;
            DateTimeOffset date;
            try { date = new DateTimeOffset(year, month, int.Parse(label.Groups[1].Value), 0, 0, 0, generated.Offset); }
            catch (ArgumentOutOfRangeException) { return null; }
            calendar.AddRange(Enumerable.Repeat(date, count));
        }
        var timeCells = Cells(times);
        if (calendar.Count != timeCells.Length) return null;
        var points = new List<(int Column, DateTimeOffset At)>();
        for (var i = 0; i < timeCells.Length; i++)
        {
            if (HasClass(timeCells[i], "title")) continue;
            if (!int.TryParse(Text(timeCells[i]), out var hour) || hour is < 0 or > 23) return null;
            points.Add((i, calendar[i].AddHours(hour)));
        }
        if (points.Count == 0) return null;
        var currentHour = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, 0, 0, local.Offset);
        var selected = points.FirstOrDefault(p => p.At == currentHour);
        if (selected.At == default) selected = points.MinBy(p => Math.Abs((p.At - now).TotalMinutes));
        if (Math.Abs((selected.At - now).TotalMinutes) > 90) return null;

        HtmlNode? Row(string css) => rows.FirstOrDefault(r => Cells(r).FirstOrDefault()?.DescendantsAndSelf().Any(n => HasClass(n, css)) == true);
        HtmlNode? Cell(HtmlNode? row) => row is null ? null : Cells(row).ElementAtOrDefault(selected.Column);
        var tempCell = Cell(Row("t_temperature"));
        var windCell = Cell(Row("t_wind_velocity"));
        var temperature = tempCell is null ? null : Number(Unit(tempCell, "t_0"));
        var wind = windCell is null ? null : Number(Unit(windCell, "wv_0"));
        if (temperature is null || wind is null || temperature is < -100 or > 70 || wind is < 0 or > 150) return null;
        var feelsCell = Cell(Row("f_temperature"));
        var feels = feelsCell is null ? null : Number(Unit(feelsCell, "t_0"));
        if (feels is null && feelsCell?.GetAttributeValue("onmouseover", "").Contains("равно значению температуры", StringComparison.OrdinalIgnoreCase) == true) feels = temperature;
        var humidityRow = rows.FirstOrDefault(r => Cells(r).FirstOrDefault()?.Descendants("a").Any(a => a.GetAttributeValue("href", "").EndsWith("#6")) == true);
        var humidity = Number(Cell(humidityRow));
        if (humidity is < 0 or > 100) humidity = null;
        var precipCell = Cell(Row("pr_0")); var precipUnit = precipCell is null ? null : Unit(precipCell, "pr_0");
        var precipitation = Number(precipUnit);
        if (precipitation is null && precipUnit?.Descendants().Any(n => HasClass(n, "wp_0")) == true) precipitation = 0;
        if (precipitation < 0) precipitation = null;
        var cloudCell = Cell(Row("t_cloud_cover"));
        var cloudUnit = cloudCell is null ? null : Unit(cloudCell, "cc_0");
        var cloudIcon = cloudUnit?.Descendants().FirstOrDefault(n => Match(n.GetAttributeValue("class", ""), @"^c[dn]\d{1,2}$").Success);
        var cloudDescription = WebUtility.HtmlDecode(cloudIcon?.GetAttributeValue("onmouseover", "") ?? "").ToLowerInvariant();
        var code = cloudDescription.Contains("ясно") || cloudIcon?.GetAttributeValue("class", "") is "cd0" or "cn0" ? 0 :
            cloudDescription.Contains("малооблачно") || cloudDescription.Contains("небольшая облачность") ? 1 :
            cloudDescription.Contains("переменная") || cloudDescription.Contains("с прояснениями") ? 2 :
            cloudDescription.Contains("пасмурно") || cloudDescription.Contains("облачно") ? 3 : -1;
        var description = WebUtility.HtmlDecode((precipUnit?.GetAttributeValue("onmouseover", "") ?? "") + " " + (cloudIcon?.GetAttributeValue("onmouseover", "") ?? "")).ToLowerInvariant();
        if (description.Contains("гроз")) code = 95;
        else if (description.Contains("снег")) code = 71;
        else if (description.Contains("лив")) code = 80;
        else if (description.Contains("морос")) code = 51;
        else if (description.Contains("дожд")) code = 61;
        else if (description.Contains("туман")) code = 45;
        else if (precipitation > 0) code = -1;
        var pressureCell = Cell(Row("t_pressure"));
        var pressure = pressureCell is null ? null : Number(Unit(pressureCell, "p_0"));
        if (pressure is < 400 or > 850) pressure = null;
        return new WeatherReading(temperature.Value, code, wind.Value, feels, humidity, precipitation,
            "RP5", sourceUrl, selected.At, pressure);
    }
}
