// 상점 팝업 — 상단은 VIP(UIVipDetail 재사용), 하단은 영구 상품 3종(perm_hull_health/perm_resource_x2/perm_reroll_max)
// 영구 상품 카드는 보상카드 버튼(RewardCardButton)을 재사용하고 비용 자리에 스토어 가격 또는 "보유 중"을 표시
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UIPopupShop : UIPopupBase
{
    [Header("Shop Popup")]
    [SerializeField] private TMP_Text m_titleText;
    [SerializeField] private UIVipDetail m_vipDetail;              // 상단 VIP 영역
    [SerializeField] private GameObject m_productCardContainer;    // 영구 상품 카드(RewardCardButton) 3개를 담은 오브젝트
    [SerializeField] private Button m_closeButton;
    [SerializeField] private Button m_backgroundButton;            // 팝업 바깥(배경) 터치로 닫기

    private const float k_cardEnterStagger = 0.07f;

    private static readonly string[] k_productIconNames = { "techno-heart", "lightning-spanner", "clockwise-rotation" };
    private static readonly string[] k_productLocKeys = { "UIPopupShop_PermHullHealth", "UIPopupShop_PermResourceX2", "UIPopupShop_PermRerollMax" };

    private RewardCardButton[] m_cardButtons;
    private System.Action m_onClose;
    private bool m_isPurchasing; // 결제 진행 중 중복 클릭 방지

    protected override void Awake()
    {
        base.Awake();
        m_cardButtons = m_productCardContainer.GetComponentsInChildren<RewardCardButton>(true);
        if (m_closeButton != null)
        {
            m_closeButton.onClick.AddListener(OnCloseClicked);
            TMP_Text closeButtonText = m_closeButton.GetComponentInChildren<TMP_Text>();
            if (closeButtonText != null)
                CommonUtility.SetUILocText(closeButtonText, "UI_Close");
        }
        if (m_backgroundButton != null)
            m_backgroundButton.onClick.AddListener(OnCloseClicked);
        EventManager.Subscribe_IapPurchaseApplied(OnIapPurchaseApplied);
    }

    private void OnDestroy()
    {
        EventManager.Unsubscribe_IapPurchaseApplied(OnIapPurchaseApplied);
    }

    public void ShowPopupShop(System.Action onClose)
    {
        base.ShowPopup();
        m_onClose = onClose;
        m_isPurchasing = false;

        if (m_titleText != null)
            CommonUtility.SetUILocText(m_titleText, "UIPopupShop_Title");
        if (m_vipDetail != null)
            m_vipDetail.Refresh();

        BindProductCards(true);
    }

    private void BindProductCards(bool playEnter)
    {
        LocalizationManager loc = LocalizationManager.Instance;
        Commander commander = DataManager.Instance.m_currentCommander;

        for (int i = 0; i < m_cardButtons.Length; i++)
        {
            if (i >= IAPManager.k_permanentProducts.Length)
            {
                m_cardButtons[i].Hide();
                continue;
            }

            int index = i;
            string productId = IAPManager.k_permanentProducts[index];
            bool isOwned = commander != null && commander.HasPermanentProduct(productId) == true;

            string nameText = loc.Get(k_productLocKeys[index] + "_Name");
            string descText = BuildDescText(index);
            string costText = isOwned == true ? loc.Get("UIPopupShop_Owned") : GetPriceText(productId);

            m_cardButtons[index].SetCustom(k_productIconNames[index], nameText, descText, costText, () => OnProductClicked(index));
            m_cardButtons[index].SetOwnedVisual(isOwned);
            m_cardButtons[index].SetInteractable(isOwned == false);
            if (playEnter == true)
            {
                float enterDelay = k_cardEnterStagger * index;
                m_cardButtons[index].PlayEnter(enterDelay);
            }
        }
    }

    private string BuildDescText(int index)
    {
        string descKey = k_productLocKeys[index] + "_Desc";
        if (IAPManager.k_permanentProducts[index] == IAPManager.PRODUCT_PERM_HULL_HEALTH)
            return LocalizationManager.Instance.Get(descKey, (object)IAPManager.k_permHullHealthBonus);
        if (IAPManager.k_permanentProducts[index] == IAPManager.PRODUCT_PERM_REROLL_MAX)
            return LocalizationManager.Instance.Get(descKey, (object)IAPManager.k_permRerollMaxBonus);
        return LocalizationManager.Instance.Get(descKey);
    }

    // 스토어 가격(현지화) — 스토어 미연결/에디터면 비어 있으므로 "구매" 문구로 대체
    public static string GetPriceText(string productId)
    {
        string price = IAPManager.Instance != null ? IAPManager.Instance.GetLocalizedPrice(productId) : string.Empty;
        if (string.IsNullOrEmpty(price) == true)
            return LocalizationManager.Instance.Get("UIPopupShop_Buy");
        return price;
    }

    private void OnProductClicked(int index)
    {
        if (m_isPurchasing == true) return;
        SoundManager.Instance.PlayFX(EFx.Button_Clicked, retrigger: true);

        string productId = IAPManager.k_permanentProducts[index];
        Commander commander = DataManager.Instance.m_currentCommander;
        if (commander != null && commander.HasPermanentProduct(productId) == true) return;

        m_isPurchasing = true;
        SetCardsInteractable(false);
        IAPManager.Instance.PurchaseProduct(productId, (success, errorCode) =>
        {
            m_isPurchasing = false;
            if (gameObject.activeInHierarchy == true)
                BindProductCards(false);
            ShowPurchaseResult(success, errorCode);
        });
    }

    private void SetCardsInteractable(bool interactable)
    {
        for (int i = 0; i < m_cardButtons.Length; i++)
            m_cardButtons[i].SetInteractable(interactable);
    }

    // 구매 결과 안내 — 유저가 결제창을 취소한 경우(서버 에러 없음)는 조용히 넘어감
    public static void ShowPurchaseResult(bool success, ServerErrorCode errorCode)
    {
        if (success == false && errorCode == ServerErrorCode.SUCCESS) return;

        string message;
        if (success == true)
            message = LocalizationManager.Instance.Get("UIPopupShop_PurchaseComplete");
        else
            message = LocalizationManager.Instance.Get("UIPopupShop_PurchaseFailed", (object)ErrorCodeMapping.GetMessage((int)errorCode));

        UIManager.Instance.ShowConfirmPopup(new ConfirmPopupConfig
        {
            message = message,
            onConfirm = () => { },
        });
    }

    private void OnIapPurchaseApplied()
    {
        if (gameObject.activeInHierarchy == false) return;
        BindProductCards(false);
    }

    private void OnCloseClicked()
    {
        SoundManager.Instance.PlayFX(EFx.Button_Clicked, retrigger: true);
        System.Action onClose = m_onClose;
        m_onClose = null;
        if (onClose != null)
            onClose.Invoke();
    }
}
