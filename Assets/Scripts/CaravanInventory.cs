using System.Collections.Generic;

public sealed class CaravanInventory
{
    public const int StartingCoins = 500;

    private readonly List<InventoryEntry> items = new List<InventoryEntry>();

    public int Coins { get; private set; }
    public IReadOnlyList<InventoryEntry> Items => items;

    public int TotalQuantity
    {
        get
        {
            int total = 0;
            foreach (InventoryEntry entry in items)
                total += entry.Quantity;
            return total;
        }
    }

    public float TotalWeight
    {
        get
        {
            float total = 0f;
            foreach (InventoryEntry entry in items)
                total += entry.Item.Weight * entry.Quantity;
            return total;
        }
    }

    public float TotalVolume
    {
        get
        {
            float total = 0f;
            foreach (InventoryEntry entry in items)
                total += entry.Item.Volume * entry.Quantity;
            return total;
        }
    }

    public CaravanInventory()
    {
        Reset();
    }

    public void Reset()
    {
        Coins = StartingCoins;
        items.Clear();
    }

    public bool TryPurchase(ItemData item, int price, out string error)
    {
        if (item == null)
        {
            error = "O item não é válido.";
            return false;
        }

        if (price < 0)
        {
            error = "O preço não pode ser negativo.";
            return false;
        }

        InventoryEntry existingEntry = FindEntry(item);
        if (existingEntry != null && existingEntry.Quantity == int.MaxValue)
        {
            error = "O inventário não pode guardar mais unidades deste item.";
            return false;
        }

        if (existingEntry == null)
        {
            if (!TrySpendCoins(price, out error))
                return false;

            items.Add(new InventoryEntry(item));
            return true;
        }

        if (!TrySpendCoins(price, out error))
            return false;

        existingEntry.AddOne();
        return true;
    }

    public bool TrySpendCoins(int amount, out string error)
    {
        if (amount < 0)
        {
            error = "O valor não pode ser negativo.";
            return false;
        }

        if (Coins < amount)
        {
            error = "Moedas insuficientes.";
            return false;
        }

        Coins -= amount;
        error = string.Empty;
        return true;
    }

    private InventoryEntry FindEntry(ItemData item)
    {
        foreach (InventoryEntry entry in items)
        {
            if (entry.Item == item)
                return entry;
        }
        return null;
    }
}

public sealed class InventoryEntry
{
    public ItemData Item { get; }
    public int Quantity { get; private set; }

    internal InventoryEntry(ItemData item)
    {
        Item = item;
        Quantity = 1;
    }

    internal void AddOne()
    {
        Quantity++;
    }
}
