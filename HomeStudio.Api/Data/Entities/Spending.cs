namespace HomeStudio.Api.Data.Entities;

// Spending is shared by the whole family (everyone on AllowedEmails), like the Family and Home projects.

/// <summary>ParentId null is a primary category (Groceries); set, it's a sub-category (Food under Groceries).</summary>
public class SpendCategory
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public Guid? ParentId { get; set; }
    public int Position { get; set; }
    public DateTime? ArchivedAt { get; set; }
}

public class Shop
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Something the family buys. The category lives here, the price on each purchase line, so the lines
/// are a price history. LastUnitPrice and LastShopId are a cached copy of the newest line, for autofill.
/// </summary>
public class Item
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public Guid CategoryId { get; set; }
    public decimal? LastUnitPrice { get; set; }
    public Guid? LastShopId { get; set; }
    public DateTime? ArchivedAt { get; set; }
}

public class Purchase
{
    public Guid Id { get; set; }

    /// <summary>Who logged it. Everyone can see and edit every purchase.</summary>
    public Guid UserId { get; set; }
    public DateOnly Date { get; set; }
    public Guid ShopId { get; set; }
    public Shop? Shop { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Came from the one-time Spending Tracker sheet import, so the import can tell it already ran.</summary>
    public bool Imported { get; set; }

    public List<PurchaseLine> Lines { get; set; } = [];
}

/// <summary>Totals aren't stored: a line is Qty × UnitPrice and a purchase is the sum of its lines.</summary>
public class PurchaseLine
{
    public Guid Id { get; set; }
    public Guid PurchaseId { get; set; }
    public Guid ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public bool OnPromotion { get; set; }
    public int Position { get; set; }
}
