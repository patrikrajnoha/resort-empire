using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>One service line on the Wave Complete screen: icon, name, guests and a status chip.</summary>
    public sealed class ServiceResultRowView : MonoBehaviour
    {
        public Image Highlight;
        public Image Icon;
        public TextMeshProUGUI Name;
        public TextMeshProUGUI Detail;
        public Image StatusChip;
        public TextMeshProUGUI Status;

        public void Show(Sprite icon, string name, string detail, string status, Color chip, Color statusText, bool highlight)
        {
            gameObject.SetActive(true);
            if (Icon != null)
            {
                Icon.sprite = icon;
                Icon.enabled = icon != null;
            }

            if (Name != null) Name.text = name;
            if (Detail != null) Detail.text = detail;
            if (Status != null)
            {
                Status.text = status;
                Status.color = statusText;
            }

            if (StatusChip != null)
            {
                StatusChip.color = chip;
                StatusChip.enabled = highlight;
            }
            // Services with problems get a tinted row so they stand out at a glance.
            if (Highlight != null) Highlight.enabled = highlight;
        }

        public void Hide()
        {
            gameObject.SetActive(false);
        }
    }
}
