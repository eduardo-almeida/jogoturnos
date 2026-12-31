using System;
using UnityEngine;

public sealed class TimeManager : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float realSecondsPerGameHour = 1f;

    private CaravanManager caravanManager;
    private float elapsedSeconds;
    private bool caravanMoving;

    public int Day { get; private set; } = 1;
    public int Hour { get; private set; }
    public bool IsCaravanMoving => caravanMoving;

    public event Action<string> OnNotification;

    private void OnValidate()
    {
        realSecondsPerGameHour = Mathf.Max(0.1f, realSecondsPerGameHour);
    }

    public void Initialize(CaravanManager manager)
    {
        caravanManager = manager ?? throw new ArgumentNullException(nameof(manager));
        ResetClock();
    }

    public void ResetClock()
    {
        Day = 1;
        Hour = 0;
        elapsedSeconds = 0f;
        caravanMoving = false;
    }

    public void SetCaravanMoving(bool moving)
    {
        caravanMoving = moving;
    }

    public bool TryWaitHours(int hours, out string error)
    {
        if (hours <= 0)
        {
            error = "O tempo de espera precisa ser maior que zero.";
            return false;
        }

        if (caravanMoving)
        {
            error = "A caravana não pode esperar enquanto está em movimento.";
            return false;
        }

        if (caravanManager == null)
        {
            error = "O relógio da caravana ainda não foi inicializado.";
            return false;
        }

        for (int i = 0; i < hours; i++)
            AdvanceOneHour();

        error = string.Empty;
        return true;
    }

    private void Update()
    {
        if (!caravanMoving || caravanManager == null || Time.timeScale <= 0f)
            return;

        elapsedSeconds += Time.unscaledDeltaTime;
        while (elapsedSeconds >= realSecondsPerGameHour)
        {
            elapsedSeconds -= realSecondsPerGameHour;
            AdvanceOneHour();
        }
    }

    private void AdvanceOneHour()
    {
        string supplyNotice = caravanManager.ConsumeHourlySupplies();

        Hour++;
        if (Hour >= 24)
        {
            Hour = 0;
            Day++;
            string wageNotice = caravanManager.PayDailyWages();
            if (!string.IsNullOrEmpty(wageNotice))
                OnNotification?.Invoke(wageNotice);
        }

        if (!string.IsNullOrEmpty(supplyNotice))
            OnNotification?.Invoke(supplyNotice);
    }
}
