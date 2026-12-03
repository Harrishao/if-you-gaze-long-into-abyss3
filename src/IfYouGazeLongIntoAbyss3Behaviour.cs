using System;
using IfYouGazeLongIntoAbyss3.Diagnostics;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3;

public class IfYouGazeLongIntoAbyss3Behaviour : MonoBehaviour
{
    private float _toastTimer;
    private string _toastText = string.Empty;
    private bool _toastStatus;
    private GUIStyle? _toastBoxStyle;
    private GUIStyle? _toastTextStyle;
    private Texture2D? _toastBgTexture;

    // IL2CPP 构造函数
    public IfYouGazeLongIntoAbyss3Behaviour(IntPtr ptr) : base(ptr)
    {
    }

    private void Awake()
    {
        Plugin.Log.LogInfo("IfYouGazeLongIntoAbyss3Behaviour initialized.");
    }

    private void OnDestroy()
    {
        if (_toastBgTexture != null)
        {
            Destroy(_toastBgTexture);
            _toastBgTexture = null;
        }

        _toastBoxStyle = null;
        _toastTextStyle = null;
    }

    private void Update()
    {
        if (_toastTimer > 0f)
        {
            // Use unscaledDeltaTime so the HUD stays responsive even if another plugin freezes Time.timeScale.
            _toastTimer -= Time.unscaledDeltaTime;
        }

        if (PluginConfig.EnableDebugDumpHotkey.Value && Input.GetKeyDown(PluginConfig.DumpUiKey.Value))
        {
            var (success, toastMessage) = UiHoverDumper.CaptureAndDump();
            ShowToast(toastMessage, success);
        }
    }

    private void OnGUI()
    {
        if (_toastTimer <= 0f)
        {
            return;
        }

        InitToastStyles();

        float width = 400f;
        float height = 44f;
        float x = (Screen.width - width) / 2f;
        float y = 40f;

        GUI.Box(new Rect(x, y, width, height), string.Empty, _toastBoxStyle!);

        Color originalColor = GUI.color;
        GUI.color = _toastStatus ? new Color(0.46f, 0.98f, 0.46f, 1f) : new Color(1f, 0.72f, 0.3f, 1f);

        string label = $"[{MyPluginInfo.PLUGIN_NAME}] {_toastText}";
        GUI.Label(new Rect(x, y, width, height), label, _toastTextStyle!);

        GUI.color = originalColor;
    }

    [HideFromIl2Cpp]
    private void ShowToast(string message, bool status)
    {
        _toastText = message;
        _toastStatus = status;
        _toastTimer = 2.0f;
    }

    [HideFromIl2Cpp]
    private void InitToastStyles()
    {
        if (_toastBoxStyle == null)
        {
            _toastBgTexture = new Texture2D(1, 1)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            _toastBgTexture.SetPixel(0, 0, new Color(0.08f, 0.08f, 0.08f, 0.85f));
            _toastBgTexture.Apply();

            _toastBoxStyle = new GUIStyle
            {
                normal = { background = _toastBgTexture }
            };
        }

        if (_toastTextStyle == null)
        {
            _toastTextStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                wordWrap = true,
                normal = { textColor = Color.white }
            };
        }
    }
}
