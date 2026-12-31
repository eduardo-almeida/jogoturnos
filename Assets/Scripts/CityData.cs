using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class CityItemStock
{
    [InspectorName("Item")]
    [SerializeField] private ItemData item;
    [InspectorName("Estoque atual")]
    [SerializeField, Min(0)] private int currentStock;

    public ItemData Item => item;
    public int CurrentStock => currentStock;

    internal void ValidateStock()
    {
        currentStock = Mathf.Max(0, currentStock);
    }
}

[CreateAssetMenu(fileName = "Nova Cidade", menuName = "Caravana/Cidade")]
public sealed class CityData : ScriptableObject
{
    [InspectorName("Nome")]
    [SerializeField] private string cityName;
    [InspectorName("Descrição")]
    [SerializeField, TextArea] private string description;
    [InspectorName("Itens produzidos (preço de venda)")]
    [SerializeField] private List<CityItemStock> producedItems = new List<CityItemStock>();
    [InspectorName("Itens consumidos (preço de compra)")]
    [SerializeField] private List<CityItemStock> consumedItems = new List<CityItemStock>();
    [InspectorName("Multiplicador de venda")]
    [SerializeField, Range(0.01f, 1f)]
    [Tooltip("Multiplica o preço base dos itens produzidos; valores abaixo de 1 ficam mais baratos.")]
    private float producedSalePriceMultiplier = 0.75f;
    [InspectorName("Multiplicador de compra")]
    [SerializeField, Min(1f)]
    [Tooltip("Multiplica o preço base dos itens consumidos; valores acima de 1 ficam mais caros.")]
    private float consumedPurchasePriceMultiplier = 1.25f;

    public string CityName => cityName;
    public string Description => description;
    public IReadOnlyList<CityItemStock> ProducedItems => producedItems;
    public IReadOnlyList<CityItemStock> ConsumedItems => consumedItems;
    public float ProducedSalePriceMultiplier => producedSalePriceMultiplier;
    public float ConsumedPurchasePriceMultiplier => consumedPurchasePriceMultiplier;

    private void OnValidate()
    {
        producedSalePriceMultiplier = Mathf.Clamp(producedSalePriceMultiplier, 0.01f, 1f);
        consumedPurchasePriceMultiplier = Mathf.Max(1f, consumedPurchasePriceMultiplier);
        ValidateStockEntries(producedItems);
        ValidateStockEntries(consumedItems);
    }

    private static void ValidateStockEntries(List<CityItemStock> entries)
    {
        if (entries == null)
            return;

        foreach (CityItemStock entry in entries)
        {
            if (entry != null)
                entry.ValidateStock();
        }
    }
}
