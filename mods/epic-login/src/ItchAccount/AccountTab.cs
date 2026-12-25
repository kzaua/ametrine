using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Events;
using TMPro;
using UnityEngine.UI;

namespace ItchAccount;

public static class AccountTab
{
    private class State
    {
        public OptionsMenuBehaviour Menu;
        public GameObject Content;
        public GameObject TabRoot;
        public TextMeshPro Status;
        public TextMeshPro Label;
        public ToggleButtonBehaviour OfflineBtn;
        public TextMeshPro OfflineLabel;
        public bool Open;
    }

    private static readonly Dictionary<int, State> States = new();
    private static bool _logged;

    public static void Install(OptionsMenuBehaviour menu)
    {
        try
        {
            if (menu == null) return;
            int id = menu.GetInstanceID();
            if (States.ContainsKey(id)) return;
            var tabs = menu.Tabs;
            if (tabs == null || ((Il2CppArrayBase<TabGroup>)(object)tabs).Count == 0) return;
            TabGroup tplTab = ((Il2CppArrayBase<TabGroup>)(object)tabs)[0];
            if (tplTab == null || tplTab.Content == null) return;
            Transform tpl = tplTab.Content.transform;
            if (menu.DisableMouseMovement == null) return;

            var st = new State { Menu = menu };

            // 内容页：直接叠在原生内容页同一位置上（不加偏移，避免整体右移）
            var content = new GameObject("Account_Content");
            content.transform.SetParent(tpl.parent, false);
            content.transform.localPosition = tpl.localPosition;
            content.transform.localRotation = tpl.localRotation;
            content.transform.localScale = tpl.localScale;
            st.Content = content;

            MakeText(menu, content.transform, "账户", new Vector3(0f, 2.02f, -1f), 2.2f, Color.white);
            st.Status = MakeText(menu, content.transform, "", new Vector3(0f, 1.60f, -1f), 1.45f,
                new Color(0.72f, 0.82f, 1f, 1f));

            MakeButton(content.transform, menu, "用 Epic 账号登录（浏览器内）", new Vector3(0f, 1.06f, -1f),
                () => { EpicLogin.BeginWeb(); Refresh(st); });
            MakeButton(content.transform, menu, "用 itch.io 登录（游戏内 WebView）", new Vector3(0f, 0.42f, -1f),
                () => { WebLogin.Show(); Refresh(st); });
            MakeButton(content.transform, menu, "从剪贴板导入 API Key", new Vector3(0f, -0.22f, -1f),
                () => { Plugin.ImportFromClipboard(); Refresh(st); });
            MakeButton(content.transform, menu, "打开 itch.io Key 页面", new Vector3(0f, -0.86f, -1f),
                () => Plugin.OpenItchKeyPage());
            st.OfflineBtn = MakeButton(content.transform, menu, "", new Vector3(0f, -1.62f, -1f),
                () => { Plugin.ToggleOffline(); Refresh(st); });
            st.OfflineLabel = st.OfflineBtn.Text;

            content.SetActive(false);

            // 标签：克隆原生竖向标签，隐藏原生文字，换自己的 TMP 标签
            Transform tabTpl = tplTab.Button.transform.parent;
            var tab = UnityEngine.Object.Instantiate(tabTpl.gameObject, tabTpl.parent);
            tab.name = "Account_Tab";
            st.TabRoot = tab;

            var tabGroup = tab.GetComponent<TabGroup>();
            var mainBtn = tabGroup != null ? tabGroup.Button : null;
            if (mainBtn == null) mainBtn = tab.GetComponentInChildren<SpriteRenderer>(true);
            foreach (var sr in tab.GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (sr != null) sr.enabled = sr == mainBtn;
            }
            if (mainBtn != null)
            {
                mainBtn.color = Color.white;
                mainBtn.sortingOrder = 600;
            }

            foreach (var tmp in tab.GetComponentsInChildren<TMP_Text>(true))
            {
                if (tmp != null) tmp.gameObject.SetActive(false);
            }

            st.Label = MakeLabel(menu, tab.transform);

            if (tabGroup != null)
            {
                tabGroup.Button = mainBtn;
                tabGroup.Content = st.Content;
                tabGroup.enabled = false;
            }

            var pb = tab.GetComponentInChildren<PassiveButton>();
            if (pb != null)
            {
                pb.OnClick = new Button.ButtonClickedEvent();
                UnityAction ua1 = new Action(() => Open(st));
                ((UnityEvent)pb.OnClick).AddListener(ua1);
            }

            PlaceTab(st);
            States[id] = st;
            Refresh(st);
            if (!_logged)
            {
                _logged = true;
                Plugin.L.LogInfo("[Account] tab built, tabs=" + ((Il2CppArrayBase<TabGroup>)(object)tabs).Count);
            }
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[Account] install failed: " + e);
        }
    }

    private static TextMeshPro MakeLabel(OptionsMenuBehaviour menu, Transform parent)
    {
        var t = UnityEngine.Object.Instantiate(menu.DisableMouseMovement.Text, parent);
        t.name = "Acc_TabLabel";
        t.text = "账户";
        t.color = Color.white;
        try
        {
            var mat = new Material(t.fontSharedMaterial);
            mat.SetColor("_FaceColor", Color.white);
            t.fontMaterial = mat;
        }
        catch { }
        t.alignment = TextAlignmentOptions.Center;
        t.enableAutoSizing = false;
        t.fontSize = 2.1f;
        t.raycastTarget = false;
        t.transform.localPosition = new Vector3(0f, 0f, -2f);
        t.transform.localRotation = Quaternion.identity;
        t.transform.localScale = Vector3.one;
        t.sortingOrder = 601;
        return t;
    }

    private static void PlaceTab(State st)
    {
        try
        {
            Transform root = st.Menu.Tabs[0].Button.transform.parent;
            float minY = root.localPosition.y;
            Transform parent = root.parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform sib = parent.GetChild(i);
                if (sib == null || sib.gameObject == st.TabRoot) continue;
                if (sib.name.Contains("Tab") || sib.GetComponent<TabGroup>() != null)
                    minY = Mathf.Min(minY, sib.localPosition.y);
            }
            st.TabRoot.transform.localPosition = new Vector3(root.localPosition.x, minY - 0.52f, root.localPosition.z);
        }
        catch { }
    }

    private static TextMeshPro MakeText(OptionsMenuBehaviour menu, Transform parent, string text, Vector3 pos, float size, Color color)
    {
        var src = menu.DisableMouseMovement.Text;
        var t = UnityEngine.Object.Instantiate(src, parent);
        t.name = "Acc_Text";
        t.text = text;
        t.transform.localPosition = pos;
        t.transform.localRotation = Quaternion.identity;
        t.transform.localScale = Vector3.one;
        t.fontSize = size;
        t.enableAutoSizing = false;
        t.alignment = TextAlignmentOptions.Center;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    private static ToggleButtonBehaviour MakeButton(Transform parent, OptionsMenuBehaviour menu, string label, Vector3 pos, Action onClick)
    {
        var btn = UnityEngine.Object.Instantiate(menu.DisableMouseMovement, parent);
        btn.name = "Acc_Btn";
        btn.gameObject.SetActive(true);
        btn.transform.localPosition = pos;
        btn.transform.localRotation = Quaternion.identity;
        btn.transform.localScale = new Vector3(0.92f, 0.92f, 1f);
        btn.Text.text = label;
        btn.Text.fontSize = 1.75f;
        btn.Text.enableAutoSizing = false;
        btn.Text.color = Color.white;
        if (btn.Background != null) btn.Background.color = new Color(0.13f, 0.17f, 0.25f, 1f);
        var pb = btn.GetComponent<PassiveButton>();
        if (pb != null)
        {
            pb.OnClick = new Button.ButtonClickedEvent();
            UnityAction ua2 = onClick;
            ((UnityEvent)pb.OnClick).AddListener(ua2);
        }
        return btn;
    }

    private static void Open(State st)
    {
        try
        {
            foreach (var tg in (Il2CppArrayBase<TabGroup>)(object)st.Menu.Tabs)
            {
                if (tg?.Content != null) tg.Content.SetActive(false);
            }
            var neon = GameObject.Find("NeonAU_Content");
            if (neon != null) neon.SetActive(false);
            st.Content.SetActive(true);
            st.Open = true;
            CloseNativeSignIn();
            Refresh(st);
        }
        catch (Exception e)
        {
            Plugin.L.LogError("[Account] open failed: " + e.Message);
        }
    }

    // 关掉原生「登录」浮层：它盖在我们的按钮上，点下去会走 Google
    private static void CloseNativeSignIn()
    {
        try
        {
            var arr = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<AccountManager>());
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                var item = arr[i];
                if (item == null) continue;
                var am = item.TryCast<AccountManager>();
                if (am == null) continue;
                try
                {
                    var s = am.signInScreen;
                    if (s == null) continue;
                    s.OnClose();
                    if (s.gameObject != null) s.gameObject.SetActive(false);
                    Plugin.L.LogInfo("[Account] 原生登录浮层已关闭 #" + i);
                }
                catch { }
            }
        }
        catch { }
    }

    public static void OnNativeTabOpened(OptionsMenuBehaviour menu, int index)
    {
        try
        {
            if (menu == null) return;
            if (!States.TryGetValue(menu.GetInstanceID(), out var st)) return;
            if (st.Content != null) st.Content.SetActive(false);
            st.Open = false;
        }
        catch { }
    }

    public static void Tick()
    {
        foreach (var st in States.Values)
        {
            if (st?.Content == null) continue;
            try
            {
                var neon = GameObject.Find("NeonAU_Content");
                if (st.Open && neon != null && neon.activeSelf)
                {
                    st.Content.SetActive(false);
                    st.Open = false;
                }
                PlaceTab(st);
                if (st.Label != null && st.Label.text != "账户") st.Label.text = "账户";
                if (st.Content.activeSelf) Refresh(st);
            }
            catch { }
        }
    }

    private static void Refresh(State st)
    {
        if (st?.Status == null) return;
        bool off = Plugin.OfflineEntry != null && Plugin.OfflineEntry.Value;
        if (EpicLogin.HasToken) st.Status.text = "Epic 凭据已就绪：" + EpicLogin.Status;
        else if (EpicLogin.WebOpen) st.Status.text = "Epic 授权中…（浏览器窗口内登录）";
        else if (off) st.Status.text = "状态：离线模式";
        else if (Plugin.HasKey) st.Status.text = "状态：已保存 " + Plugin.MaskedKey;
        else st.Status.text = "状态：未设置 Key（游客）";
        if (st.OfflineLabel != null) st.OfflineLabel.text = "离线模式：" + (off ? "开" : "关");
    }
}


