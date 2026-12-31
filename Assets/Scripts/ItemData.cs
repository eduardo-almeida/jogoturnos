using UnityEngine;

public enum ItemCategory
{
    [InspectorName("Comida")]
    Food,
    [InspectorName("Água")]
    Water,
    [InspectorName("Mercadoria")]
    Goods,
    [InspectorName("Equipamento")]
    Equipment
}

public enum CaravanSupplyType
{
    [InspectorName("Nenhum")]
    None,
    [InspectorName("Comida")]
    Food,
    [InspectorName("Água")]
    Water
}

[CreateAssetMenu(fileName = "Novo Item", menuName = "Caravana/Item")]
public sealed class ItemData : ScriptableObject
{
    [InspectorName("Nome")]
    [SerializeField] private string itemName;
    [InspectorName("Descrição")]
    [SerializeField, TextArea] private string description;
    [InspectorName("Ícone")]
    [SerializeField] private Sprite icon;
    [InspectorName("Peso (kg)")]
    [SerializeField, Min(0f), Tooltip("Peso em quilogramas.")] private float weight;
    [InspectorName("Volume (L)")]
    [SerializeField, Min(0f), Tooltip("Volume em litros.")] private float volume;
    [InspectorName("Preço Base")]
    [SerializeField, Min(0), Tooltip("Preço base em moedas.")] private int basePrice;
    [InspectorName("Categoria")]
    [SerializeField] private ItemCategory category;
    [InspectorName("Máximo por pilha")]
    [SerializeField, Min(1), Tooltip("Use 1 para itens que não podem ser empilhados.")]
    private int maxStackSize = 99;
    [InspectorName("Suprimento da caravana")]
    [SerializeField] private CaravanSupplyType caravanSupplyType;
    [InspectorName("Unidades de suprimento")]
    [SerializeField, Min(0.01f)] private float caravanSupplyAmount = 1f;

    public string ItemName => itemName;
    public string Description => description;
    public Sprite Icon => icon;
    public float Weight => weight;
    public float Volume => volume;
    public int BasePrice => basePrice;
    public ItemCategory Category => category;
    public int MaxStackSize => maxStackSize;
    public CaravanSupplyType CaravanSupplyType => caravanSupplyType;
    public float CaravanSupplyAmount => caravanSupplyAmount;

    private void OnValidate()
    {
        weight = Mathf.Max(0f, weight);
        volume = Mathf.Max(0f, volume);
        basePrice = Mathf.Max(0, basePrice);
        maxStackSize = Mathf.Max(1, maxStackSize);
        caravanSupplyAmount = Mathf.Max(0.01f, caravanSupplyAmount);
    }
}
