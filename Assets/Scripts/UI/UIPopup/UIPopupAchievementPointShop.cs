// 업적포인트 구매 팝업 — 업적 화면의 + 버튼으로 열림, 소모성 묶음 4종(ap_500/1000/5000/10000)
// 카드는 보상카드 버튼(RewardCardButton)을 재사용하고 비용 자리에 스토어 가격을 표시
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UIPopupAchievementPointShop : UIPopupBase
{
    [Header("Achievement Point Shop Popup")]
    [SerializeField] private TMP_Text m_titleText;
    [SerializeField] private TMP_Text m_ownedPointText;            // 보유 업적포인트
    [SerializeField] private GameObject m_productCardContainer;    // 묶음 카드(RewardCardButton) 4개를 담은 오브젝트
    [SerializeField] private Button m_closeButton;
    [SerializeField] private Button m_backgroundButton;            // 팝업 바깥(배경) 터치로 닫기

    private const float k_cardEnterStagger = 0.07f;
    private const string k_achievementPointIconName = "achievement";
    private const string k_amountTextPath = "Image/AmountText"; // 카드 아이콘 위에 겹친 수량 텍스트(묶음마다 아이콘이 같아 수량으로 구분)

    private RewardCardButton[] m_cardButtons;
    private TMP_Text[] m_amountTexts;
    private System.Action m_onClose;
    private bool m_isPurchasing; // 결제 진행 중 중복 클릭 방지

    protected override void Awake()
    {
        base.Awake();
        m_cardButtons = m_productCardContainer.GetComponentsInChildren<RewardCardButton>(true);
        m_amountTexts = new TMP_Text[m_cardButtons.Length];
        for (int i = 0; i < m_cardButtons.Length; i++)
        {
            Transform amountTransform = m_cardButtons[i].transform.Find(k_amountTextPath);
            if (amountTransform != null)
                m_amountTexts[i] = amountTransform.GetComponent<TMP_Text>();
        }
        if (m_closeButton != null)
        {
            m_closeButton.onClick.AddListener(OnCloseClicked);
            TMP_Text closeButtonText = m_closeButton.GetComponentInChildren<TMP_Text>();
            if (closeButtonText != null)
                CommonUtility.SetUILocText(closeButtonText, "UI_Close");
        }
        if (m_backgroundButton != null)
            m_backgroundButton.onClick.AddListener(OnCloseClicked);
        EventManager.Subscribe_AchievementPointChanged(OnAchievementPointChanged);
    }

    private void OnDestroy()
    {
        EventManager.Unsubscribe_AchievementPointChanged(OnAchievementPointChanged);
    }

    public void ShowPopupAchievementPointShop(System.Action onClose)
    {
        base.ShowPopup();
        m_onClose = onClose;
        m_isPurchasing = false;

        if (m_titleText != null)
            CommonUtility.SetUILocText(m_titleText, "UIPopupAchievementPointShop_Title");
        RefreshOwnedPoint();
        BindCards();
    }

    private void BindCards()
    {
        LocalizationManager loc = LocalizationManager.Instance;
        for (int i = 0; i < m_cardButtons.Length; i++)
        {
            if (i >= IAPManager.k_achievementPointProducts.Length)
            {
                m_cardButtons[i].Hide();
                continue;
            }

            int index = i;
            string productId = IAPManager.k_achievementPointProducts[index];
            string amountText = CommonUtility.FormatNumber(IAPManager.k_achievementPointAmounts[index]);
            string nameText = loc.Get("UIPopupAchievementPointShop_PackName", (object)amountText);
            string descText = loc.Get("UIPopupAchievementPointShop_PackDesc", (object)amountText);
            string costText = UIPopupShop.GetPriceText(productId);

            m_cardButtons[index].SetCustom(k_achievementPointIconName, nameText, descText, costText, () => OnPackClicked(index));
            m_cardButtons[index].SetInteractable(true);
            if (m_amountTexts[index] != null)
                m_amountTexts[index].text = amountText;
            float enterDelay = k_cardEnterStagger * index;
            m_cardButtons[index].PlayEnter(enterDelay);
        }
    }

    private void RefreshOwnedPoint()
    {
        if (m_ownedPointText == null) return;
        Commander commander = DataManager.Instance.m_currentCommander;
        int achievementPoint = commander != null ? commander.GetAchievementPoint() : 0;
        string pointText = CommonUtility.FormatNumber(achievementPoint);
        m_ownedPointText.text = LocalizationManager.Instance.Get("UIPopupAchievementPointShop_Owned", (object)pointText);
    }

    private void OnPackClicked(int index)
    {
        if (m_isPurchasing == true) return;
        SoundManager.Instance.PlayFX(EFx.Button_Clicked, retrigger: true);

        m_isPurchasing = true;
        SetCardsInteractable(false);
        string productId = IAPManager.k_achievementPointProducts[index];
        IAPManager.Instance.PurchaseProduct(productId, (success, errorCode) =>
        {
            m_isPurchasing = false;
            SetCardsInteractable(true);
            UIPopupShop.ShowPurchaseResult(success, errorCode);
        });
    }

    private void SetCardsInteractable(bool interactable)
    {
        for (int i = 0; i < m_cardButtons.Length; i++)
            m_cardButtons[i].SetInteractable(interactable);
    }

    private void OnAchievementPointChanged(int achievementPoint)
    {
        if (gameObject.activeInHierarchy == false) return;
        RefreshOwnedPoint();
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
