using HomeStudio.Shared.Spending;

namespace HomeStudio.Api.Spending;

/// <summary>Works out a month's totals from flat purchase lines. Pure, so the sums are easy to check.</summary>
public static class MonthSummary
{
    public record Row(
        Guid PurchaseId,
        DateOnly Date,
        string Shop,
        string Item,
        Guid SubId,
        string SubName,
        Guid PrimaryId,
        string PrimaryName,
        decimal Qty,
        decimal UnitPrice,
        bool OnPromotion)
    {
        public decimal Total => SpendMath.LineTotal(Qty, UnitPrice);
    }

    public const int TopItemCount = 8;
    public const int ShopCount = 6;

    public static SpendMonthDto Build(int year, int month, IReadOnlyList<Row> rows, decimal? previousTotal, DateOnly? firstDate, DateOnly? lastDate)
    {
        var categories = rows
            .GroupBy(r => r.PrimaryId)
            .Select(primary =>
            {
                var head = primary.First();
                var subs = primary
                    .GroupBy(r => r.SubId)
                    .Select(sub => Category(sub.Key, sub.First().SubName, sub, []))
                    .OrderByDescending(c => c.Total).ThenBy(c => c.Name)
                    .ToList();
                return Category(primary.Key, head.PrimaryName, primary, subs);
            })
            .OrderByDescending(c => c.Total).ThenBy(c => c.Name)
            .ToList();

        var weeks = new List<SpendMonthWeek>();
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        for (var from = first; from <= last;)
        {
            // Weeks run Monday to Sunday, like the weekly pot in the planner.
            var daysToSunday = ((int)DayOfWeek.Sunday - (int)from.DayOfWeek + 7) % 7;
            var to = from.AddDays(daysToSunday);
            if (to > last) to = last;
            var inWeek = rows.Where(r => r.Date >= from && r.Date <= to).ToList();
            weeks.Add(new SpendMonthWeek(from, to, inWeek.Sum(r => r.Total), inWeek.Where(r => r.OnPromotion).Sum(r => r.Total)));
            from = to.AddDays(1);
        }

        var shops = rows
            .GroupBy(r => r.Shop, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SpendMonthShop(g.First().Shop, g.Sum(r => r.Total), g.Select(r => r.PurchaseId).Distinct().Count()))
            .OrderByDescending(s => s.Total).ThenBy(s => s.Name)
            .Take(ShopCount)
            .ToList();

        var items = rows
            .GroupBy(r => r.Item, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SpendMonthItem(g.First().Item, g.Sum(r => r.Qty), g.Sum(r => r.Total), g.Count(r => r.OnPromotion), g.Count()))
            .OrderByDescending(i => i.Total).ThenBy(i => i.Name)
            .Take(TopItemCount)
            .ToList();

        return new SpendMonthDto(
            year,
            month,
            rows.Sum(r => r.Total),
            rows.Select(r => r.PurchaseId).Distinct().Count(),
            rows.Count,
            rows.Count(r => r.OnPromotion),
            rows.Where(r => r.OnPromotion).Sum(r => r.Total),
            previousTotal,
            firstDate,
            lastDate,
            categories,
            weeks,
            shops,
            items);
    }

    private static SpendMonthCategory Category(Guid id, string name, IEnumerable<Row> rows, List<SpendMonthCategory> subs)
    {
        var list = rows as IReadOnlyCollection<Row> ?? rows.ToList();
        return new SpendMonthCategory(
            id,
            name,
            list.Sum(r => r.Total),
            list.Count,
            list.Count(r => r.OnPromotion),
            list.Where(r => r.OnPromotion).Sum(r => r.Total),
            subs);
    }
}
