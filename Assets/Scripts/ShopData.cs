using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "Nova Loja", menuName = "Caravana/Loja")]
public sealed class ShopData : ScriptableObject
{
    [SerializeField] private string shopName;
    [SerializeField, TextArea] private string description;
    [SerializeField] private List<ItemData> items = new List<ItemData>();

    public string ShopName => shopName;
    public string Description => description;
    public IReadOnlyList<ItemData> Items => items;
}
