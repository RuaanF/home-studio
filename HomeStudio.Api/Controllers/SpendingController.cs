using System.Globalization;
using System.Text;
using HomeStudio.Api.Auth;
using HomeStudio.Api.Data;
using HomeStudio.Api.Data.Entities;
using HomeStudio.Api.Spending;
using HomeStudio.Shared.Spending;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeStudio.Api.Controllers;

/// <summary>
/// Purchases, item by item. Everything here is shared by the family: anyone who can sign in sees and
/// edits every purchase, and a purchase's UserId only says who logged it.
/// </summary>
[ApiController]
[Route("api/spending")]
[Authorize(Policy = AllowedUser.Policy)]
public class SpendingController(AppDbContext db, ILogger<SpendingController> logger) : ControllerBase
{
    private const int MaxImportBytes = 2 * 1024 * 1024;

    /// <summary>Categories, shops and items for the form's pickers and autocomplete.</summary>
    [HttpGet("setup")]
    public async Task<ActionResult<SpendingSetupDto>> Setup()
    {
        if (await User.GetUserIdAsync(db) == null) return Forbid();
        return await SetupDto();
    }

    /// <summary>One month's spending: totals, promo share, categories, weeks, shops and top items.</summary>
    [HttpGet("month")]
    public async Task<ActionResult<SpendMonthDto>> Month([FromQuery] int year, [FromQuery] int month)
    {
        if (await User.GetUserIdAsync(db) == null) return Forbid();
        if (year is < 2000 or > 2100 || month is < 1 or > 12) return BadRequest("Pick a month between 2000 and 2100.");

        var start = new DateOnly(year, month, 1);
        var end = start.AddMonths(1);
        var previousStart = start.AddMonths(-1);

        var categories = await db.SpendCategories.ToDictionaryAsync(c => c.Id);
        var lines = await (
                from l in db.PurchaseLines
                join p in db.Purchases on l.PurchaseId equals p.Id
                where p.Date >= start && p.Date < end
                select new
                {
                    l.PurchaseId,
                    p.Date,
                    Shop = p.Shop!.Name,
                    Item = l.Item!.Name,
                    l.Item.CategoryId,
                    l.Qty,
                    l.UnitPrice,
                    l.OnPromotion
                })
            .ToListAsync();

        var rows = lines.Select(l =>
        {
            var sub = categories.GetValueOrDefault(l.CategoryId);
            var primary = sub?.ParentId is { } parentId ? categories.GetValueOrDefault(parentId) : sub;
            return new MonthSummary.Row(
                l.PurchaseId, l.Date, l.Shop, l.Item,
                sub?.Id ?? Guid.Empty, sub?.Name ?? "Uncategorised",
                primary?.Id ?? Guid.Empty, primary?.Name ?? "Uncategorised",
                l.Qty, l.UnitPrice, l.OnPromotion);
        }).ToList();

        var previous = await (
                from l in db.PurchaseLines
                join p in db.Purchases on l.PurchaseId equals p.Id
                where p.Date >= previousStart && p.Date < start
                select new { l.Qty, l.UnitPrice })
            .ToListAsync();
        decimal? previousTotal = previous.Count == 0 ? null : previous.Sum(l => SpendMath.LineTotal(l.Qty, l.UnitPrice));

        var firstDate = await db.Purchases.OrderBy(p => p.Date).Select(p => (DateOnly?)p.Date).FirstOrDefaultAsync();
        var lastDate = await db.Purchases.OrderByDescending(p => p.Date).Select(p => (DateOnly?)p.Date).FirstOrDefaultAsync();

        return MonthSummary.Build(year, month, rows, previousTotal, firstDate, lastDate);
    }

    [HttpPost("categories")]
    public async Task<ActionResult<SpendingSetupDto>> CreateCategory(CreateSpendCategoryRequest request)
    {
        if (await User.GetUserIdAsync(db) == null) return Forbid();

        var name = SheetImport.Normalise(request.Name ?? "");
        var parentName = SheetImport.Normalise(request.ParentName ?? "");
        if (name.Length is 0 or > 60) return BadRequest("Category name must be 1 to 60 characters.");
        if (parentName.Length > 60) return BadRequest("Category name must be 1 to 60 characters.");

        var categories = await db.SpendCategories.Where(c => c.ArchivedAt == null).ToListAsync();
        if (parentName.Length == 0)
        {
            FindOrAddCategory(categories, name, null);
        }
        else
        {
            var parent = FindOrAddCategory(categories, parentName, null);
            if (parent.ParentId != null) return BadRequest($"{parent.Name} is a sub-category.");
            FindOrAddCategory(categories, name, parent.Id);
        }
        await db.SaveChangesAsync();
        return await SetupDto();
    }

    /// <summary>The newest purchases first, with their lines.</summary>
    [HttpGet("purchases")]
    public async Task<ActionResult<List<PurchaseDto>>> List([FromQuery] int take = 30)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        take = Math.Clamp(take, 1, 200);
        var purchases = await PurchasesQuery()
            .OrderByDescending(p => p.Date).ThenByDescending(p => p.CreatedAt)
            .Take(take)
            .ToListAsync();
        var names = await MemberNames(userId.Value);
        return purchases.Select(p => ToDto(p, names)).ToList();
    }

    [HttpGet("purchases/{id:guid}")]
    public async Task<ActionResult<PurchaseDto>> Get(Guid id)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var purchase = await PurchasesQuery().FirstOrDefaultAsync(p => p.Id == id);
        if (purchase == null) return NotFound();
        return ToDto(purchase, await MemberNames(userId.Value));
    }

    /// <summary>For "Repeat last purchase": the newest purchase at that shop, or the newest at all. 204 when there's none.</summary>
    [HttpGet("purchases/last")]
    public async Task<ActionResult<PurchaseDto>> Last([FromQuery] string? shop)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var query = PurchasesQuery();
        var shopName = SheetImport.Normalise(shop ?? "").ToLower();
        if (shopName.Length > 0 && await db.Shops.AnyAsync(s => s.Name.ToLower() == shopName))
        {
            query = query.Where(p => p.Shop!.Name.ToLower() == shopName);
        }
        var purchase = await query.OrderByDescending(p => p.Date).ThenByDescending(p => p.CreatedAt).FirstOrDefaultAsync();
        if (purchase == null) return NoContent();
        return ToDto(purchase, await MemberNames(userId.Value));
    }

    [HttpPost("purchases")]
    public async Task<ActionResult<PurchaseDto>> Create(SavePurchaseRequest request)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var purchase = new Purchase { Id = Guid.NewGuid(), UserId = userId.Value, CreatedAt = DateTime.UtcNow };
        var error = await Apply(purchase, request);
        if (error != null) return BadRequest(error);

        db.Purchases.Add(purchase);
        await db.SaveChangesAsync();
        await RefreshLastPrices(purchase.Lines.Select(l => l.ItemId));
        logger.LogInformation("Purchase {PurchaseId} logged by user {UserId}: {Lines} lines", purchase.Id, userId, purchase.Lines.Count);

        var saved = await PurchasesQuery().FirstAsync(p => p.Id == purchase.Id);
        return ToDto(saved, await MemberNames(userId.Value));
    }

    /// <summary>Replaces the purchase's date, shop, note and all its lines. Who logged it stays the same.</summary>
    [HttpPut("purchases/{id:guid}")]
    public async Task<ActionResult<PurchaseDto>> Update(Guid id, SavePurchaseRequest request)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var purchase = await db.Purchases.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == id);
        if (purchase == null) return NotFound();

        var oldItems = purchase.Lines.Select(l => l.ItemId).ToList();
        db.PurchaseLines.RemoveRange(purchase.Lines);
        purchase.Lines = [];
        var error = await Apply(purchase, request);
        if (error != null) return BadRequest(error);

        await db.SaveChangesAsync();
        await RefreshLastPrices(oldItems.Concat(purchase.Lines.Select(l => l.ItemId)));

        var saved = await PurchasesQuery().FirstAsync(p => p.Id == purchase.Id);
        return ToDto(saved, await MemberNames(userId.Value));
    }

    [HttpDelete("purchases/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var purchase = await db.Purchases.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == id);
        if (purchase == null) return NotFound();

        var items = purchase.Lines.Select(l => l.ItemId).ToList();
        db.Purchases.Remove(purchase);
        await db.SaveChangesAsync();
        await RefreshLastPrices(items);
        logger.LogInformation("Purchase {PurchaseId} deleted by user {UserId}", id, userId);
        return NoContent();
    }

    /// <summary>
    /// One-time import of the Spending Tracker sheet, sent as the CSV export of that tab.
    /// With dryRun it only reports what it would do. Refused once an import has run, so it can't double up.
    /// </summary>
    [HttpPost("import")]
    public async Task<ActionResult<SpendImportSummary>> Import([FromQuery] bool dryRun = true)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var already = await db.Purchases.Where(p => p.Imported).OrderBy(p => p.CreatedAt).Select(p => (DateTime?)p.CreatedAt).FirstOrDefaultAsync();
        if (already != null)
        {
            return Conflict($"The sheet was already imported on {already.Value:d MMM yyyy}, so it won't import again.");
        }

        string csv;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8))
        {
            var buffer = new char[MaxImportBytes + 1];
            var read = await reader.ReadBlockAsync(buffer, 0, buffer.Length);
            if (read > MaxImportBytes) return BadRequest("That file is too big for the import (2 MB at most).");
            csv = new string(buffer, 0, read);
        }

        SheetImport.Result parsed;
        try
        {
            parsed = SheetImport.Parse(csv);
        }
        catch (FormatException ex)
        {
            return BadRequest(ex.Message);
        }
        if (parsed.Rows.Count == 0) return BadRequest("No purchases found in that file. Export the Spending Tracker tab as CSV.");

        var notes = new List<string>(parsed.Notes.Take(10));
        if (parsed.Notes.Count > 10) notes.Add($"…and {parsed.Notes.Count - 10} more skipped rows.");

        // Categories: primaries first, then subs under them. Names match whatever their case or spacing.
        var categories = await db.SpendCategories.Where(c => c.ArchivedAt == null).ToListAsync();
        var categoriesBefore = categories.Count;
        var subs = new Dictionary<(string, string), SpendCategory>();
        foreach (var row in parsed.Rows)
        {
            var key = (row.Primary.ToLowerInvariant(), row.Sub.ToLowerInvariant());
            if (subs.ContainsKey(key)) continue;
            var primary = FindOrAddCategory(categories, row.Primary, null);
            subs[key] = FindOrAddCategory(categories, row.Sub, primary.Id);
        }

        var shops = await db.Shops.ToListAsync();
        var shopsBefore = shops.Count;
        var shopByName = shops.GroupBy(s => s.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        foreach (var name in parsed.Rows.Select(r => r.Shop))
        {
            if (shopByName.ContainsKey(name.ToLowerInvariant())) continue;
            var shop = new Shop { Id = Guid.NewGuid(), Name = name, CreatedAt = DateTime.UtcNow };
            shopByName[name.ToLowerInvariant()] = shop;
            db.Shops.Add(shop);
        }

        // An item filed under different categories over time keeps the newest one.
        var items = await db.Items.ToListAsync();
        var itemByName = items.GroupBy(i => i.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        var newItems = 0;
        var mixedCategories = 0;
        foreach (var group in parsed.Rows.GroupBy(r => r.Item.ToLowerInvariant()))
        {
            if (group.Select(r => (r.Primary.ToLowerInvariant(), r.Sub.ToLowerInvariant())).Distinct().Count() > 1) mixedCategories++;
            if (itemByName.ContainsKey(group.Key)) continue;
            var newest = group.OrderBy(r => r.Date).ThenBy(r => r.RowNumber).Last();
            var item = new Item
            {
                Id = Guid.NewGuid(),
                Name = newest.Item,
                CategoryId = subs[(newest.Primary.ToLowerInvariant(), newest.Sub.ToLowerInvariant())].Id
            };
            itemByName[group.Key] = item;
            db.Items.Add(item);
            newItems++;
        }
        if (mixedCategories > 0)
        {
            notes.Add($"{mixedCategories} item(s) were filed under more than one category in the sheet; each keeps its most recent one.");
        }

        // Rows on the same day at the same shop become one purchase, in sheet order.
        var purchases = new List<Purchase>();
        var created = DateTime.UtcNow;
        foreach (var group in parsed.Rows.GroupBy(r => (r.Date, r.Shop.ToLowerInvariant())).OrderBy(g => g.Key.Date).ThenBy(g => g.First().RowNumber))
        {
            var purchase = new Purchase
            {
                Id = Guid.NewGuid(),
                UserId = userId.Value,
                Date = group.Key.Date,
                ShopId = shopByName[group.Key.Item2].Id,
                CreatedAt = created,
                Imported = true
            };
            var position = 0;
            foreach (var row in group.OrderBy(r => r.RowNumber))
            {
                purchase.Lines.Add(new PurchaseLine
                {
                    Id = Guid.NewGuid(),
                    PurchaseId = purchase.Id,
                    ItemId = itemByName[row.Item.ToLowerInvariant()].Id,
                    Qty = row.Qty,
                    UnitPrice = row.UnitPrice,
                    OnPromotion = row.OnPromotion,
                    Position = position++
                });
            }
            purchases.Add(purchase);
            // Keeps CreatedAt in sheet order, so same-day purchases list the way they were written.
            created = created.AddMilliseconds(1);
        }

        var examples = parsed.Rows.Where(r => r.Qty != 1).Take(12)
            .Select(r => new SpendImportQtyExample(r.Text, r.Item, r.Qty)).ToList();
        var summary = new SpendImportSummary(
            dryRun,
            purchases.Count,
            parsed.Rows.Count,
            newItems,
            shopByName.Count - shopsBefore,
            categories.Count - categoriesBefore,
            parsed.Rows.Sum(r => r.Amount),
            parsed.Rows.Min(r => r.Date),
            parsed.Rows.Max(r => r.Date),
            parsed.Skipped,
            notes,
            examples);

        if (dryRun) return summary;

        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Purchases.AddRange(purchases);
        await db.SaveChangesAsync();
        await RefreshLastPrices(itemByName.Values.Select(i => i.Id));
        await transaction.CommitAsync();

        logger.LogInformation("Spending sheet imported by user {UserId}: {Purchases} purchases, {Lines} lines", userId, purchases.Count, parsed.Rows.Count);
        return summary;
    }

    /// <summary>Every purchase line as CSV, for a spreadsheet or a backup.</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export()
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var purchases = await PurchasesQuery().OrderBy(p => p.Date).ThenBy(p => p.CreatedAt).ToListAsync();
        var categories = await db.SpendCategories.ToDictionaryAsync(c => c.Id);
        var names = await MemberNames(userId.Value);

        var csv = new StringBuilder();
        csv.AppendLine("Date,Shop,Item,Primary Category,Sub-Category,Qty,Unit Price (R),Amount (R),On Promotion,Logged By,Note");
        foreach (var purchase in purchases)
        {
            foreach (var line in purchase.Lines.OrderBy(l => l.Position))
            {
                categories.TryGetValue(line.Item!.CategoryId, out var sub);
                SpendCategory? primary = null;
                if (sub?.ParentId is { } parentId) categories.TryGetValue(parentId, out primary);
                csv.AppendLine(string.Join(',',
                    purchase.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Csv(purchase.Shop!.Name),
                    Csv(line.Item.Name),
                    Csv(primary?.Name ?? sub?.Name ?? ""),
                    Csv(primary == null ? "" : sub?.Name ?? ""),
                    line.Qty.ToString("0.###", CultureInfo.InvariantCulture),
                    line.UnitPrice.ToString("0.00##", CultureInfo.InvariantCulture),
                    SpendMath.LineTotal(line.Qty, line.UnitPrice).ToString("0.00", CultureInfo.InvariantCulture),
                    line.OnPromotion ? "TRUE" : "FALSE",
                    Csv(names.GetValueOrDefault(purchase.UserId, "")),
                    Csv(purchase.Note ?? "")));
            }
        }
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return File(bytes, "text/csv", $"spending-{DateTime.UtcNow:yyyy-MM-dd}.csv");
    }

    // Fills the purchase from the request: validates it, finds or makes the shop and the items.
    // Returns an error for the person, or null when it's fine.
    private async Task<string?> Apply(Purchase purchase, SavePurchaseRequest request)
    {
        if (request.Lines == null || request.Lines.Count == 0) return "Add at least one item.";
        if (request.Lines.Count > SpendMath.MaxLines) return $"A purchase can have {SpendMath.MaxLines} lines at most.";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (request.Date < new DateOnly(2000, 1, 1) || request.Date > today.AddDays(2)) return "That date doesn't look right.";

        var shopName = SheetImport.Normalise(request.ShopName ?? "");
        if (shopName.Length is 0 or > SpendMath.NameMax) return "Shop must be 1 to 120 characters.";
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > 300) return "Note can be 300 characters at most.";

        var shopKey = shopName.ToLower();
        var shop = await db.Shops.FirstOrDefaultAsync(s => s.Name.ToLower() == shopKey);
        if (shop == null)
        {
            shop = new Shop { Id = Guid.NewGuid(), Name = shopName, CreatedAt = DateTime.UtcNow };
            db.Shops.Add(shop);
        }

        var subIds = await db.SpendCategories.Where(c => c.ParentId != null && c.ArchivedAt == null).Select(c => c.Id).ToListAsync();
        var ids = request.Lines.Where(l => l.ItemId != null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var names = request.Lines.Select(l => SheetImport.Normalise(l.ItemName ?? "").ToLower()).Where(n => n.Length > 0).Distinct().ToList();
        var known = await db.Items.Where(i => ids.Contains(i.Id) || names.Contains(i.Name.ToLower())).ToListAsync();
        var byName = known.GroupBy(i => i.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.OrderBy(i => i.ArchivedAt != null).First());

        var position = 0;
        foreach (var line in request.Lines)
        {
            var n = position + 1;
            var name = SheetImport.Normalise(line.ItemName ?? "");
            if (line.Qty <= 0 || line.Qty > 10000) return $"Line {n}: qty must be more than 0.";
            if (line.UnitPrice < 0 || line.UnitPrice > 1_000_000) return $"Line {n}: price can't be negative.";
            if (line.CategoryId != null && !subIds.Contains(line.CategoryId.Value)) return $"Line {n}: pick a sub-category, like Groceries › Food.";

            var item = line.ItemId is { } id ? known.FirstOrDefault(i => i.Id == id) : null;
            if (item == null && name.Length > 0) byName.TryGetValue(name.ToLowerInvariant(), out item);
            if (item == null)
            {
                if (name.Length is 0 or > SpendMath.NameMax) return $"Line {n}: item must be 1 to 120 characters.";
                if (line.CategoryId == null) return $"Line {n}: “{name}” is new, so pick a category for it.";
                item = new Item { Id = Guid.NewGuid(), Name = name, CategoryId = line.CategoryId.Value };
                db.Items.Add(item);
                byName[name.ToLowerInvariant()] = item;
            }
            else
            {
                // Category lives on the item, so changing it on a line moves the item.
                if (line.CategoryId is { } categoryId) item.CategoryId = categoryId;
                item.ArchivedAt = null;
            }

            // Added through the DbSet so an edit inserts these rows rather than trying to update them.
            var purchaseLine = new PurchaseLine
            {
                Id = Guid.NewGuid(),
                PurchaseId = purchase.Id,
                ItemId = item.Id,
                Qty = Math.Round(line.Qty, 3),
                UnitPrice = Math.Round(line.UnitPrice, 4),
                OnPromotion = line.OnPromotion,
                Position = position++
            };
            db.PurchaseLines.Add(purchaseLine);
            purchase.Lines.Add(purchaseLine);
        }

        purchase.Date = request.Date;
        purchase.ShopId = shop.Id;
        purchase.Note = note;
        return null;
    }

    /// <summary>Sets each item's LastUnitPrice and LastShopId from its newest line, so editing an old purchase doesn't overwrite them.</summary>
    private async Task RefreshLastPrices(IEnumerable<Guid> itemIds)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0) return;

        var lines = await db.PurchaseLines
            .Where(l => ids.Contains(l.ItemId))
            .Join(db.Purchases, l => l.PurchaseId, p => p.Id, (l, p) => new { l.ItemId, l.UnitPrice, l.Position, p.Date, p.CreatedAt, p.ShopId })
            .ToListAsync();
        var newest = lines.GroupBy(l => l.ItemId).ToDictionary(
            g => g.Key,
            g => g.OrderByDescending(l => l.Date).ThenByDescending(l => l.CreatedAt).ThenByDescending(l => l.Position).First());

        var items = await db.Items.Where(i => ids.Contains(i.Id)).ToListAsync();
        foreach (var item in items)
        {
            if (newest.TryGetValue(item.Id, out var last))
            {
                item.LastUnitPrice = last.UnitPrice;
                item.LastShopId = last.ShopId;
            }
            else
            {
                item.LastUnitPrice = null;
                item.LastShopId = null;
            }
        }
        await db.SaveChangesAsync();
    }

    // Finds a category by name (any case) under the parent, or adds it at the end.
    private SpendCategory FindOrAddCategory(List<SpendCategory> categories, string name, Guid? parentId)
    {
        var found = categories.FirstOrDefault(c => c.ParentId == parentId && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        if (found != null) return found;
        var category = new SpendCategory
        {
            Id = Guid.NewGuid(),
            Name = name,
            ParentId = parentId,
            Position = categories.Count(c => c.ParentId == parentId)
        };
        categories.Add(category);
        db.SpendCategories.Add(category);
        return category;
    }

    private async Task<SpendingSetupDto> SetupDto()
    {
        var categories = await db.SpendCategories.Where(c => c.ArchivedAt == null)
            .OrderBy(c => c.Position).ThenBy(c => c.Name)
            .Select(c => new SpendCategoryDto(c.Id, c.Name, c.ParentId, c.Position))
            .ToListAsync();
        var shops = await db.Shops.OrderBy(s => s.Name).Select(s => new ShopDto(s.Id, s.Name)).ToListAsync();
        var items = await db.Items.Where(i => i.ArchivedAt == null).OrderBy(i => i.Name)
            .Select(i => new ItemDto(i.Id, i.Name, i.CategoryId, i.LastUnitPrice, i.LastShopId))
            .ToListAsync();
        return new SpendingSetupDto(categories, shops, items);
    }

    private IQueryable<Purchase> PurchasesQuery() =>
        db.Purchases.Include(p => p.Shop).Include(p => p.Lines).ThenInclude(l => l.Item);

    private async Task<Dictionary<Guid, string>> MemberNames(Guid userId) =>
        (await Family.MembersAsync(db, userId)).ToDictionary(m => m.Id, m => m.Name);

    private static PurchaseDto ToDto(Purchase p, Dictionary<Guid, string> names) => new(
        p.Id,
        p.Date,
        p.ShopId,
        p.Shop?.Name ?? "",
        p.Note,
        p.UserId,
        names.GetValueOrDefault(p.UserId, ""),
        p.CreatedAt,
        p.Lines.OrderBy(l => l.Position)
            .Select(l => new PurchaseLineDto(l.Id, l.ItemId, l.Item?.Name ?? "", l.Item?.CategoryId ?? Guid.Empty, l.Qty, l.UnitPrice, l.OnPromotion, l.Position))
            .ToList());

    // Quotes a CSV field when it holds a comma, quote or line break. A leading = + - @ is
    // prefixed with ' so a spreadsheet doesn't run it as a formula.
    private static string Csv(string value)
    {
        if (value.Length > 0 && "=+-@".Contains(value[0])) value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
