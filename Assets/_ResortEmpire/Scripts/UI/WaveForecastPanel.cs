using UnityEngine.InputSystem;
using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    [DisallowMultipleComponent]
    public sealed class WaveForecastPanel : MonoBehaviour
    {
        [Serializable]
        private struct ServiceIcon
        {
            public NeedType Need;
            public Sprite Icon;
        }

        [SerializeField] private RectTransform card;
        [SerializeField] private ScrollRect services;
        [SerializeField] private VerticalLayoutGroup serviceRows;
        [SerializeField] private WaveForecastRow rowTemplate;
        [SerializeField] private TextMeshProUGUI title;
        [SerializeField] private TextMeshProUGUI total;
        [SerializeField] private Button closeButton;
        [SerializeField] private ServiceIcon[] serviceIcons;

        private readonly List<WaveForecastRow> rows = new();
        private ResortGameplayBootstrap gameplay;
        private float maxWidth;
        private float maxRowsHeight;
        private float cardOverhead;
        private int rowCount;

        private void Awake()
        {
            maxWidth = card.rect.width;
            maxRowsHeight = services.viewport.rect.height;
            cardOverhead = card.rect.height - maxRowsHeight;
        }

        private void OnEnable()
        {
            if (gameplay == null) gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            closeButton.onClick.AddListener(Close);
            if (gameplay == null) return;
            gameplay.BuildingsChanged += Refresh;
            Refresh(gameplay.Buildings);
            services.verticalNormalizedPosition = 1f;
        }

        private void OnDisable()
        {
            closeButton.onClick.RemoveListener(Close);
            if (gameplay != null) gameplay.BuildingsChanged -= Refresh;
        }

        private void Update()
        {
            if (!DebugModalState.BlocksInput && (Keyboard.current?.escapeKey.wasPressedThisFrame == true))
                Close();
        }

        private void Close() => gameObject.SetActive(false);

        private void Refresh(IReadOnlyList<BuildingStateSnapshot> _)
        {
            var forecast = gameplay.NextWaveForecast;
            if (!forecast.HasWave)
            {
                Close();
                return;
            }

            title.text = "WAVE " + forecast.WaveId + " FORECAST";
            total.text = ResortUiText.Number(forecast.DemandTotal);
            rowCount = forecast.Demand.Count;
            while (rows.Count < rowCount)
                rows.Add(Instantiate(rowTemplate, serviceRows.transform));

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                row.gameObject.SetActive(i < rowCount);
                if (i >= rowCount) continue;

                var service = forecast.Demand[i];
                row.Bind(service, IconFor(service.NeedType));
            }
            FitCard();
        }

        private Sprite IconFor(NeedType need)
        {
            foreach (var entry in serviceIcons)
                if (entry.Need == need) return entry.Icon;
            return null;
        }

        private void OnRectTransformDimensionsChange()
        {
            if (isActiveAndEnabled && maxWidth > 0f) FitCard();
        }

        private void FitCard()
        {
            const float margin = 48f;
            var area = ((RectTransform)transform).rect;
            var rowHeight = ((RectTransform)rowTemplate.transform).rect.height;
            var contentHeight = rowCount * rowHeight + Mathf.Max(0, rowCount - 1) * serviceRows.spacing;
            var rowsHeight = Mathf.Min(contentHeight, maxRowsHeight, Mathf.Max(0f, area.height - cardOverhead - margin));
            card.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Min(maxWidth, Mathf.Max(0f, area.width - margin)));
            card.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, cardOverhead + rowsHeight);
        }
    }
}
