using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SharkTank.UI
{
    public sealed class EscapeIgnoringTMPInputField : TMP_InputField
    {
        public override void OnUpdateSelected(BaseEventData eventData)
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                return;
            }

            base.OnUpdateSelected(eventData);
        }
    }
}
