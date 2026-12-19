namespace HomeStudio.Shared.Spending;

// Spending is shared by everyone who can sign in. UserId on a purchase only records who logged it.

/// <summary>A primary category (ParentId null, like Groceries) or a sub-category under one (like Food).</summary>
public record SpendCategoryDto(Guid Id, string Name, Guid? ParentId, int Position);

public record ShopDto(Guid Id, string Name);

/// <summary>Something they buy often. Its category lives here; the price lives on each purchase line.</summary>
public record ItemDto(Guid Id, string Name, Guid CategoryId, decimal? LastUnitPrice, Guid? LastShopId);

/// <summary>Everything the add purchase form needs for its pickers and autocomplete.</summary>
public record SpendingSetupDto(List<SpendCategoryDto> Categories, List<ShopDto> Shops, List<ItemDto> Items);

public record PurchaseLineDto(Guid Id, Guid ItemId, string ItemName, Guid CategoryId, decimal Qty, decimal UnitPrice, bool OnPromotion, int Position)
{
    public decimal Total => SpendMath.LineTotal(Qty, UnitPrice);
}

public record PurchaseDto(
    Guid Id,
    DateOnly Date,
    Guid ShopId,
    string ShopName,
    string? Note,
    Guid LoggedById,
    string LoggedBy,
    DateTime CreatedAt,
    List<PurchaseLineDto> Lines)
{
    public decimal Total => Lines.Sum(l => l.Total);
}

/// <summary>
/// One line of the form. ItemId when they picked a known item; otherwise ItemName makes a new item,
/// which needs a (sub-)CategoryId. A CategoryId on a known item moves that item to the new category.
/// </summary>
public record SavePurchaseLine(Guid? ItemId, string ItemName, Guid? CategoryId, decimal Qty, decimal UnitPrice, bool OnPromotion);

/// <summary>Shop is by name: a name that isn't known yet becomes a new shop.</summary>
public record SavePurchaseRequest(DateOnly Date, string ShopName, string? Note, List<SavePurchaseLine> Lines);

/// <summary>A new category. With ParentName it's a sub-category; a parent that doesn't exist yet is made too.</summary>
public record CreateSpendCategoryRequest(string Name, string? ParentName);

/// <summary>What the sheet import found (DryRun) or did.</summary>
public record SpendImportSummary(
    bool DryRun,
    int Purchases,
    int Lines,
    int NewItems,
    int NewShops,
    int NewCategories,
    decimal Total,
    DateOnly? From,
    DateOnly? To,
    int SkippedRows,
    List<string> Notes,
    List<SpendImportQtyExample> QtyExamples);

/// <summary>How an item text was read: "Ice Lolly x 2" became Ice Lolly, qty 2.</summary>
public record SpendImportQtyExample(string Text, string Item, decimal Qty);

public static class SpendMath
{
    /// <summary>Qty × unit price, to the cent. A purchase's total is the sum of these, so nothing is stored that could drift.</summary>
    public static decimal LineTotal(decimal qty, decimal unitPrice) => Math.Round(qty * unitPrice, 2, MidpointRounding.AwayFromZero);

    /// <summary>part as a share of whole, 0 to 100 with one decimal; 0 when whole is 0.</summary>
    public static decimal Percent(decimal part, decimal whole) => whole == 0 ? 0 : Math.Round(part * 100 / whole, 1, MidpointRounding.AwayFromZero);

    public const int MaxLines = 200;
    public const int NameMax = 120;
}

/// <summary>
/// One month of spending, worked out from the purchase lines. "Items" means purchase lines, so
/// 3 x milk on one line counts once. Promo shares are given both ways: by items and by money.
/// </summary>
public record SpendMonthDto(
    int Year,
    int Month,
    decimal Total,
    int Purchases,
    int Lines,
    int PromoLines,
    decimal PromoTotal,
    decimal? PreviousTotal,
    DateOnly? FirstDate,
    DateOnly? LastDate,
    List<SpendMonthCategory> Categories,
    List<SpendMonthWeek> Weeks,
    List<SpendMonthShop> Shops,
    List<SpendMonthItem> TopItems)
{
    public decimal PromoItemsPercent => SpendMath.Percent(PromoLines, Lines);
    public decimal PromoMoneyPercent => SpendMath.Percent(PromoTotal, Total);
}

/// <summary>A primary category with its sub-categories in Subs, or a sub-category with Subs empty.</summary>
public record SpendMonthCategory(Guid Id, string Name, decimal Total, int Lines, int PromoLines, decimal PromoTotal, List<SpendMonthCategory> Subs)
{
    public decimal PromoItemsPercent => SpendMath.Percent(PromoLines, Lines);
    public decimal PromoMoneyPercent => SpendMath.Percent(PromoTotal, Total);
}

/// <summary>A Monday-to-Sunday week, cut to the days that fall inside the month.</summary>
public record SpendMonthWeek(DateOnly From, DateOnly To, decimal Total, decimal PromoTotal);

public record SpendMonthShop(string Name, decimal Total, int Purchases);

public record SpendMonthItem(string Name, decimal Qty, decimal Total, int PromoLines, int Lines);
