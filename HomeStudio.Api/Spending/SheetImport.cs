using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HomeStudio.Api.Spending;

/// <summary>
/// Reads a CSV export of the "Spending Tracker" sheet tab. Columns are found by their headings:
/// Date Spent, Primary Category, Sub-Category, Item/Description, On Promotion, Shop, Amount (R).
/// Each row is one item. Pure parsing, no database: the controller turns rows into purchases.
/// </summary>
public static partial class SheetImport
{
    public record Row(int RowNumber, DateOnly Date, string Primary, string Sub, string Text, string Item, decimal Qty, decimal UnitPrice, decimal Amount, bool OnPromotion, string Shop);

    public record Result(List<Row> Rows, int Skipped, List<string> Notes);

    /// <summary>A qty above this in "x 18" is more likely pack size ("Eggs x 18") than how many were bought.</summary>
    public const int MaxParsedQty = 12;

    private static readonly string[] DateFormats =
        ["d MMM yyyy", "dd MMM yyyy", "d MMMM yyyy", "yyyy-MM-dd", "yyyy/MM/dd", "d/M/yyyy", "dd/MM/yyyy", "d-MMM-yyyy", "d MMM yy"];

    public static Result Parse(string csv)
    {
        var table = ReadCsv(csv);
        var notes = new List<string>();
        if (table.Count == 0) throw new FormatException("The file is empty.");

        var header = table[0].Select(h => Normalise(h).ToLowerInvariant()).ToList();
        int Col(params string[] names)
        {
            foreach (var name in names)
            {
                var i = header.FindIndex(h => h == name || h.StartsWith(name));
                if (i >= 0) return i;
            }
            return -1;
        }

        var date = Col("date spent", "date");
        var primary = Col("primary category", "primary");
        var sub = Col("sub-category", "sub category", "subcategory", "sub");
        var item = Col("item/description", "item", "description");
        var promo = Col("on promotion", "promotion", "promo");
        var shop = Col("shop", "store");
        var amount = Col("amount (r)", "amount");
        var missing = new List<string>();
        if (date < 0) missing.Add("Date Spent");
        if (item < 0) missing.Add("Item/Description");
        if (shop < 0) missing.Add("Shop");
        if (amount < 0) missing.Add("Amount (R)");
        if (missing.Count > 0) throw new FormatException($"The file has no {string.Join(", ", missing)} column. Export the Spending Tracker tab as CSV.");

        var rows = new List<Row>();
        var skipped = 0;
        DateOnly? lastDate = null;
        for (var r = 1; r < table.Count; r++)
        {
            var cells = table[r];
            string Cell(int i) => i >= 0 && i < cells.Count ? Normalise(cells[i]) : "";
            var rowNumber = r + 1;

            var text = Cell(item);
            var amountText = Cell(amount);
            if (text.Length == 0 && amountText.Length == 0 && Cell(shop).Length == 0) continue; // empty row
            if (text.Equals("NEW MONTH", StringComparison.OrdinalIgnoreCase) || Cell(primary).Equals("NEW MONTH", StringComparison.OrdinalIgnoreCase))
            {
                skipped++;
                continue;
            }
            if (text.Length == 0)
            {
                // The running total at the bottom, or a half-filled row.
                skipped++;
                continue;
            }

            var dateText = Cell(date);
            DateOnly rowDate;
            if (dateText.Length == 0)
            {
                // A few rows leave the date blank under a dated row: they belong to the same day.
                if (lastDate == null)
                {
                    skipped++;
                    notes.Add($"Row {rowNumber} skipped: no date.");
                    continue;
                }
                rowDate = lastDate.Value;
            }
            else if (DateOnly.TryParseExact(dateText, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                rowDate = parsed;
            }
            else
            {
                skipped++;
                notes.Add($"Row {rowNumber} skipped: can't read the date \"{dateText}\".");
                continue;
            }
            lastDate = rowDate;

            if (!TryMoney(amountText, out var money))
            {
                skipped++;
                notes.Add($"Row {rowNumber} skipped: can't read the amount \"{amountText}\".");
                continue;
            }
            if (money <= 0)
            {
                skipped++;
                continue;
            }

            var (name, qty) = SplitQty(text);
            var shopName = Cell(shop);
            if (shopName.Length == 0) shopName = "Unknown shop";
            var primaryName = Cell(primary);
            var subName = Cell(sub);
            if (primaryName.Length == 0) primaryName = "Uncategorised";
            if (subName.Length == 0) subName = "Other";

            rows.Add(new Row(
                rowNumber,
                rowDate,
                Clip(primaryName, 60),
                Clip(subName, 60),
                text,
                Clip(name, 120),
                qty,
                Math.Round(money / qty, 4, MidpointRounding.AwayFromZero),
                money,
                IsTrue(Cell(promo)),
                Clip(shopName, 120)));
        }

        return new Result(rows, skipped, notes);
    }

    /// <summary>
    /// "2 x 5 Pack Noodles" is 2 of "5 Pack Noodles"; "Ice Lolly x 2" and "Yoghurt x 6 (2)" are 2.
    /// "Eggs x 18" stays one item called "Eggs x 18", because 18 is the pack size.
    /// </summary>
    public static (string Name, decimal Qty) SplitQty(string text)
    {
        text = Normalise(text);
        var m = LeadingQty().Match(text);
        if (m.Success && TryQty(m.Groups[1].Value, out var lead)) return (Normalise(m.Groups[2].Value), lead);
        m = TrailingQty().Match(text);
        if (m.Success && TryQty(m.Groups[2].Value, out var trail)) return (Normalise(m.Groups[1].Value), trail);
        m = BracketQty().Match(text);
        if (m.Success && TryQty(m.Groups[2].Value, out var bracket)) return (Normalise(m.Groups[1].Value), bracket);
        return (text, 1);
    }

    private static bool TryQty(string text, out decimal qty)
    {
        qty = 1;
        if (!int.TryParse(text, out var n) || n < 1 || n > MaxParsedQty) return false;
        qty = n;
        return true;
    }

    [GeneratedRegex(@"^(\d{1,3})\s*[xX×]\s+(.+)$")]
    private static partial Regex LeadingQty();

    [GeneratedRegex(@"^(.+?)\s+[xX×]\s*(\d{1,3})$")]
    private static partial Regex TrailingQty();

    [GeneratedRegex(@"^(.+?)\s*\((\d{1,3})\)$")]
    private static partial Regex BracketQty();

    /// <summary>"58", "58.50", "R 1 915,50", "R1,915.50".</summary>
    public static bool TryMoney(string text, out decimal value)
    {
        value = 0;
        var cleaned = new string(text.Where(c => char.IsDigit(c) || c is '.' or ',' or '-').ToArray());
        if (cleaned.Length == 0) return false;
        var lastDot = cleaned.LastIndexOf('.');
        var lastComma = cleaned.LastIndexOf(',');
        var decimals = cleaned.Length - lastComma - 1;
        // Comma is the decimal mark when it comes last with one or two digits after it ("58,50").
        cleaned = lastComma > lastDot && decimals is > 0 and <= 2
            ? cleaned[..lastComma].Replace(".", "").Replace(",", "") + "." + cleaned[(lastComma + 1)..]
            : cleaned.Replace(",", "");
        return decimal.TryParse(cleaned, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsTrue(string text) =>
        text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || text.Equals("yes", StringComparison.OrdinalIgnoreCase)
        || text == "1" || text.Equals("y", StringComparison.OrdinalIgnoreCase);

    /// <summary>Trims and collapses runs of spaces, so "Personal " and "Personal" are the same category.</summary>
    public static string Normalise(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd();

    /// <summary>RFC 4180 CSV: quoted fields may hold commas, quotes ("") and line breaks.</summary>
    public static List<List<string>> ReadCsv(string csv)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var i = 0;
        if (csv.Length > 0 && csv[0] == '\uFEFF') i = 1;
        for (; i < csv.Length; i++)
        {
            var c = csv[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                }
                else field.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': quoted = true; break;
                case ',': row.Add(field.ToString()); field.Clear(); break;
                case '\r': break;
                case '\n':
                    row.Add(field.ToString()); field.Clear();
                    rows.Add(row); row = [];
                    break;
                default: field.Append(c); break;
            }
        }
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }
        return rows;
    }
}
