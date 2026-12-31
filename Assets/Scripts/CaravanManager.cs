using System;
using System.Collections.Generic;

public sealed class CaravanManager
{
    public const float StartingFood = 12f;
    public const float StartingWater = 24f;
    public const int StartingMercenaryCount = 3;
    public const int StartingDailyWage = 5;

    private readonly CaravanInventory inventory;
    private readonly List<CaravanMercenary> mercenaries = new List<CaravanMercenary>();
    private bool foodShortageNotified;
    private bool waterShortageNotified;

    public IReadOnlyList<CaravanMercenary> Mercenaries => mercenaries;
    public float FoodStock { get; private set; }
    public float WaterStock { get; private set; }
    public bool FoodShortageActive { get; private set; }
    public bool WaterShortageActive { get; private set; }

    public int LivingMercenaryCount
    {
        get
        {
            int count = 0;
            foreach (CaravanMercenary mercenary in mercenaries)
            {
                if (mercenary.IsAlive)
                    count++;
            }
            return count;
        }
    }

    public float AverageHealth => GetAverageStat(true);
    public float AverageMorale => GetAverageStat(false);

    public CaravanManager(CaravanInventory inventory)
    {
        this.inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        Reset();
    }

    public void Reset()
    {
        FoodStock = StartingFood;
        WaterStock = StartingWater;
        FoodShortageActive = false;
        WaterShortageActive = false;
        foodShortageNotified = false;
        waterShortageNotified = false;
        mercenaries.Clear();

        for (int i = 0; i < StartingMercenaryCount; i++)
            mercenaries.Add(new CaravanMercenary("Mercenário " + (i + 1), StartingDailyWage));
    }

    public string ConsumeHourlySupplies()
    {
        int livingCount = LivingMercenaryCount;
        if (livingCount == 0)
            return string.Empty;

        float foodStock = FoodStock;
        float waterStock = WaterStock;
        bool hadFood = ConsumeStock(ref foodStock, livingCount / 24f);
        bool hadWater = ConsumeStock(ref waterStock, livingCount * 2f / 24f);
        FoodStock = foodStock;
        WaterStock = waterStock;
        FoodShortageActive = !hadFood;
        WaterShortageActive = !hadWater;

        foreach (CaravanMercenary mercenary in mercenaries)
        {
            if (mercenary.IsAlive && (!hadFood || !hadWater))
                mercenary.ApplyShortage((hadFood ? 0 : 1) + (hadWater ? 0 : 1));
        }

        List<string> notices = new List<string>();
        if (!hadFood && !foodShortageNotified)
            notices.Add("A comida acabou; vida e moral dos mercenários estão caindo.");
        if (!hadWater && !waterShortageNotified)
            notices.Add("A água acabou; vida e moral dos mercenários estão caindo.");

        foodShortageNotified = !hadFood;
        waterShortageNotified = !hadWater;
        return string.Join(" ", notices);
    }

    public string PayDailyWages()
    {
        int totalWages = 0;
        foreach (CaravanMercenary mercenary in mercenaries)
        {
            if (mercenary.IsAlive)
                totalWages += mercenary.DailyWage;
        }

        if (totalWages == 0)
            return string.Empty;

        if (inventory.TrySpendCoins(totalWages, out _))
            return "Salários pagos: " + totalWages + " moedas.";

        foreach (CaravanMercenary mercenary in mercenaries)
        {
            if (mercenary.IsAlive)
                mercenary.ReduceMorale(5);
        }

        return "Moedas insuficientes para os salários; a moral dos mercenários caiu.";
    }

    public bool TryPurchaseSupply(ItemData item, int price, out string error)
    {
        if (item == null ||
            (item.CaravanSupplyType != CaravanSupplyType.Food &&
             item.CaravanSupplyType != CaravanSupplyType.Water))
        {
            error = "Este item não é um suprimento da caravana.";
            return false;
        }

        if (float.IsNaN(item.CaravanSupplyAmount) ||
            float.IsInfinity(item.CaravanSupplyAmount) ||
            item.CaravanSupplyAmount <= 0f)
        {
            error = "A quantidade de suprimento do item é inválida.";
            return false;
        }

        if (price < 0)
        {
            error = "O preço não pode ser negativo.";
            return false;
        }

        if (!inventory.TrySpendCoins(price, out error))
            return false;

        AddSupply(item.CaravanSupplyType, item.CaravanSupplyAmount);
        error = string.Empty;
        return true;
    }

    private void AddSupply(CaravanSupplyType supplyType, float amount)
    {
        if (supplyType == CaravanSupplyType.Food)
        {
            FoodStock += amount;
            FoodShortageActive = false;
            foodShortageNotified = false;
        }
        else if (supplyType == CaravanSupplyType.Water)
        {
            WaterStock += amount;
            WaterShortageActive = false;
            waterShortageNotified = false;
        }
    }

    private static bool ConsumeStock(ref float stock, float amount)
    {
        if (stock + 0.0001f < amount)
        {
            stock = 0f;
            return false;
        }

        stock = Math.Max(0f, stock - amount);
        return true;
    }

    private float GetAverageStat(bool health)
    {
        if (mercenaries.Count == 0)
            return 0f;

        int total = 0;
        foreach (CaravanMercenary mercenary in mercenaries)
            total += health ? mercenary.Health : mercenary.Morale;
        return total / (float)mercenaries.Count;
    }
}

public sealed class CaravanMercenary
{
    public string Name { get; }
    public int Health { get; private set; }
    public int Morale { get; private set; }
    public int DailyWage { get; }
    public bool IsAlive => Health > 0;

    internal CaravanMercenary(string name, int dailyWage)
    {
        Name = name;
        DailyWage = dailyWage;
        Health = 100;
        Morale = 100;
    }

    internal void ApplyShortage(int amount)
    {
        Health = Math.Max(0, Health - amount);
        ReduceMorale(amount);
    }

    internal void ReduceMorale(int amount)
    {
        Morale = Math.Max(0, Morale - amount);
    }
}
