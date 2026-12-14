using ResortEmpire.Gameplay.Integration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    public sealed class WaveForecastRow : MonoBehaviour
    {
        [SerializeField] private Image icon;
        [SerializeField] private TextMeshProUGUI need;
        [SerializeField] private TextMeshProUGUI service;
        [SerializeField] private TextMeshProUGUI demand;

        public void Bind(WaveForecastDemand forecast, Sprite sprite)
        {
            gameObject.name = forecast.NeedType + "ForecastRow";
            icon.sprite = sprite;
            icon.enabled = sprite != null;
            need.text = ResortUiText.NeedName(forecast.NeedType);
            service.text = ResortUiText.BuildingName(forecast.BuildingId);
            demand.text = ResortUiText.Number(forecast.DemandTotal);
        }
    }
}
