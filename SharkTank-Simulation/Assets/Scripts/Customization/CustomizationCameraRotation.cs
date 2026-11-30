using UnityEngine;
using System.Collections;

public class CustomizationCameraRotation : MonoBehaviour
{
        public enum MenuState
    {
        PlayerCustomize,
        JudgesCustomize
    }

    [Header("Settings")]
    public float rotationDuration = 0.5f;
    
    // Starts on Player Customize by default
    private MenuState currentMenu = MenuState.PlayerCustomize;
    private bool isRotating = false;

    // Hook this up to your "Player Customize" button
    public void SelectPlayerCustomize()
    {
        TrySwitchMenu(MenuState.PlayerCustomize);
    }

    // Hook this up to your "Judges Customize" button
    public void SelectJudgesCustomize()
    {
        TrySwitchMenu(MenuState.JudgesCustomize);
    }

    private void TrySwitchMenu(MenuState targetMenu)
    {
        // Ignore the click if this menu is already selected or the camera is moving
        if (currentMenu == targetMenu || isRotating)
        {
            return;
        }

        currentMenu = targetMenu;
        StartCoroutine(Rotate180Coroutine());
    }

    private IEnumerator Rotate180Coroutine()
    {
        isRotating = true;

        Quaternion startRotation = transform.rotation;
        Quaternion endRotation = startRotation * Quaternion.Euler(0f, 180f, 0f);

        float elapsedTime = 0f;

        while (elapsedTime < rotationDuration)
        {
            elapsedTime += Time.unscaledDeltaTime;
            float percentage = elapsedTime / rotationDuration;
            float smoothCurve = Mathf.SmoothStep(0f, 1f, percentage);

            transform.rotation = Quaternion.Slerp(startRotation, endRotation, smoothCurve);
            yield return null;
        }

        transform.rotation = endRotation;
        isRotating = false;
    }
}
