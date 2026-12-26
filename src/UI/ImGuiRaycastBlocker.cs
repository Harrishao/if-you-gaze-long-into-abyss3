using UnityEngine;
using UnityEngine.UI;

namespace IfYouGazeLongIntoAbyss3.UI;

public sealed class ImGuiRaycastBlocker
{
    private const int BlockerSortingOrder = 30000;

    private GameObject? _canvasGo;
    private RectTransform? _panelTransform;
    private bool _suppressed;
    private bool _lastVisible;
    private ControlPanelRect _lastRect;

    public void Sync(bool visible, ControlPanelRect panelRect)
    {
        _lastVisible = visible;
        _lastRect = panelRect;

        bool shouldBeActive = visible && !_suppressed;
        if (!shouldBeActive)
        {
            if (_canvasGo != null && _canvasGo.activeSelf)
            {
                _canvasGo.SetActive(false);
            }
            return;
        }

        EnsureInitialized();
        if (_canvasGo == null)
        {
            return;
        }

        if (!_canvasGo.activeSelf)
        {
            _canvasGo.SetActive(true);
        }

        if (_panelTransform != null)
        {
            _panelTransform.anchoredPosition = new Vector2(panelRect.X, -panelRect.Y);
            _panelTransform.sizeDelta = new Vector2(panelRect.Width, panelRect.Height);
        }
    }

    public void SetSuppressed(bool suppressed)
    {
        if (_suppressed == suppressed)
        {
            return;
        }

        _suppressed = suppressed;
        if (_suppressed)
        {
            if (_canvasGo != null && _canvasGo.activeSelf)
            {
                _canvasGo.SetActive(false);
            }
        }
        else
        {
            Sync(_lastVisible, _lastRect);
        }
    }

    public void Dispose()
    {
        if (_canvasGo != null)
        {
            _canvasGo.SetActive(false);
            UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null;
            _panelTransform = null;
        }
    }

    private void EnsureInitialized()
    {
        if (_canvasGo != null && _panelTransform != null)
        {
            return;
        }

        if (_canvasGo != null)
        {
            UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null;
            _panelTransform = null;
        }

        var canvasGo = new GameObject("IfYouGazeLongIntoAbyss3_ImGuiBlocker");
        UnityEngine.Object.DontDestroyOnLoad(canvasGo);
        canvasGo.hideFlags = HideFlags.HideAndDontSave;

        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = BlockerSortingOrder;
        canvas.scaleFactor = 1f;

        var raycaster = canvasGo.AddComponent<GraphicRaycaster>();
        raycaster.ignoreReversedGraphics = false;
        raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

        var panelGo = new GameObject("PanelBlocker");
        panelGo.transform.SetParent(canvasGo.transform, false);
        panelGo.hideFlags = HideFlags.HideAndDontSave;

        var image = panelGo.AddComponent<Image>();
        image.color = new Color(0f, 0f, 0f, 0.004f);
        image.raycastTarget = true;
        if (image.canvasRenderer != null)
        {
            image.canvasRenderer.cullTransparentMesh = false;
            image.canvasRenderer.cull = false;
        }

        var rectTransform = panelGo.GetComponent<RectTransform>();
        if (rectTransform != null)
        {
            rectTransform.anchorMin = new Vector2(0f, 1f);
            rectTransform.anchorMax = new Vector2(0f, 1f);
            rectTransform.pivot = new Vector2(0f, 1f);
        }

        _canvasGo = canvasGo;
        _panelTransform = rectTransform;
    }
}
