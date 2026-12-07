using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PurgeFPS
{
    /// <summary>
    /// One answer button in the dialogue box. The Dialogue Manager clones the "ChoiceTemplate" object that
    /// has this component, once per answer. Restyle the template however you like (images, fonts, sizes, extra
    /// decoration); only the references below have to stay assigned.
    /// </summary>
    [AddComponentMenu("Dialogue/Dialogue Choice View")]
    public class DialogueChoiceView : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
    {
        [Header("REFERENCES")]
        [Tooltip("Background that changes color when this answer is selected. Optional.")]
        public Graphic background;

        [Tooltip("Shows the answer text.")]
        public TMP_Text label;

        [Tooltip("Optional object that is only visible while this answer is selected (an arrow, a bar...).")]
        public GameObject selectedMarker;

        [Header("COLORS")]
        public Color normalBackground = new Color(0f, 0f, 0f, 0f);
        public Color selectedBackground = new Color(0.2f, 1f, 0.35f, 0.22f);
        public Color normalTextColor = new Color(0.75f, 0.8f, 0.75f, 1f);
        public Color selectedTextColor = Color.white;

        DialogueManager owner;
        int index;

        public void Setup(DialogueManager manager, int choiceIndex, string text)
        {
            owner = manager;
            index = choiceIndex;

            if (label != null)
                label.text = text;

            SetSelected(false);
        }

        public void SetSelected(bool isSelected)
        {
            if (background != null)
                background.color = isSelected ? selectedBackground : normalBackground;

            if (label != null)
                label.color = isSelected ? selectedTextColor : normalTextColor;

            if (selectedMarker != null)
                selectedMarker.SetActive(isSelected);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (owner != null)
                owner.HoverChoice(index);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (owner != null && eventData.button == PointerEventData.InputButton.Left)
                owner.ClickChoice(index);
        }
    }
}