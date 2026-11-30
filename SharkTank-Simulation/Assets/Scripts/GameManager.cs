using System;
using UnityEngine;

public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    public const int JudgeCount = 3;
    public const int ModifierCount = 2; // M1 y M2
    public const int MinValue = 1;      // el valor más bajo del slider
    public const int MaxValue = 5;      // el valor más alto del slider
    public static readonly PartType[] Parts = { PartType.Face, PartType.Hair, PartType.Clothes };

    [Serializable]
    private sealed class JudgeSettings
    {
        public string name;
        public int[] modifiers = new int[ModifierCount];
    }

    private readonly JudgeSettings[] judges =
    {
        new JudgeSettings { name = "Master Shark", modifiers = new[] { 1, 3 } },
        new JudgeSettings { name = "Don Capital", modifiers = new[] { 5, 2 } },
        new JudgeSettings { name = "Dr. Sabor", modifiers = new[] { 4, 5 } }
    };

    private readonly int[] playerSelection = new int[3];

    // Se crea solo antes de cargar cualquier escena: no hace falta ponerlo en el Hierarchy
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;
        new GameObject("GameManager").AddComponent<GameManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        Load();
    }

    // ---- Jugador ----
    public int GetPart(PartType part) => playerSelection[(int)part];

    public void SetPart(PartType part, int index) => playerSelection[(int)part] = index;

    // Aplica la selección guardada a un personaje que ya está en la escena
    public void ApplyTo(CharacterCustomizer target)
    {
        foreach (PartType part in Parts)
        {
            target.SetPart(part, GetPart(part));
        }
    }

    // ---- Jueces ---- (judge: 0, 1 o 2 | modifier: 0 = M1, 1 = M2)
    public string GetJudgeName(int judge) => judges[judge].name;

    public void SetJudgeName(int judge, string name) => judges[judge].name = name;

    // Valor de 1 a 5. Ej: GetJudgeValue(0, 0) -> M1 del primer juez
    public int GetJudgeValue(int judge, int modifier) => judges[judge].modifiers[modifier];

    // Guarda el valor, limitado entre MinValue y MaxValue
    public void SetJudgeValue(int judge, int modifier, int value)
    {
        judges[judge].modifiers[modifier] = Mathf.Clamp(value, MinValue, MaxValue);
    }

    // ---- Guardado ----
    public void Save()
    {
        foreach (PartType part in Parts)
        {
            PlayerPrefs.SetInt(PlayerKey(part), GetPart(part));
        }

        for (int j = 0; j < JudgeCount; j++)
        {
            for (int m = 0; m < ModifierCount; m++)
            {
                PlayerPrefs.SetInt(JudgeKey(j, m), GetJudgeValue(j, m));
            }
        }

        PlayerPrefs.Save();
    }

    private void Load()
    {
        foreach (PartType part in Parts)
        {
            playerSelection[(int)part] = PlayerPrefs.GetInt(PlayerKey(part), 0);
        }

        for (int j = 0; j < JudgeCount; j++)
        {
            for (int m = 0; m < ModifierCount; m++)
            {
                SetJudgeValue(j, m, PlayerPrefs.GetInt(JudgeKey(j, m), judges[j].modifiers[m]));
            }
        }
    }

    private static string PlayerKey(PartType part) => "GM_Player_" + part;

    // Nombre nuevo (_Value) para no chocar con lo guardado en versiones anteriores
    private static string JudgeKey(int judge, int modifier) => "GM_Judge_" + judge + "_M" + (modifier + 1) + "_Value";
}