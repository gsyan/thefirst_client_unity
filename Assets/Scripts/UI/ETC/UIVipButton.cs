using UnityEngine;
using UnityEngine.UI;

// VIP 버튼 얼굴 아이콘 — 버튼은 항상 활성 상태라 상점 팝업 열림/닫힘과 무관하게 랭크 아이콘만 갱신
// 클릭하면 상점 팝업(UIPopupShop: 상단 VIP + 하단 영구 상품)을 엶 — 버튼 아래 로컬 팝오버(UIVipDetail)는 숨긴 채로 둠
public class UIVipButton : MonoBehaviour
{
    [SerializeField] private Image m_rankImage;
    private Button m_button;
    private UIVipDetail m_panelVip;

    private void Awake()
    {
        EventManager.Subscribe_VipStatusChanged(OnVipStatusChanged);

        m_panelVip = GetComponentInChildren<UIVipDetail>(true);
        if (m_panelVip != null)
            m_panelVip.gameObject.SetActive(false);

        m_button = GetComponent<Button>();
        if (m_button != null)
            m_button.onClick.AddListener(OnClickOpenShop);
    }

    private void OnClickOpenShop()
    {
        SoundManager.Instance.PlayFX(EFx.Button_Clicked, retrigger: true);
        UIManager.Instance.ShowShopPopup();
    }

    private void Start()
    {
        RefreshRankIcon();
    }

    private void OnDestroy()
    {
        EventManager.Unsubscribe_VipStatusChanged(OnVipStatusChanged);
    }

    private void OnVipStatusChanged()
    {
        RefreshRankIcon();
    }

    private void RefreshRankIcon()
    {
        if (m_rankImage == null) return;
        if (IAPManager.Instance == null) return;

        bool isAdmiral = IAPManager.Instance.IsVipActive();
        m_rankImage.sprite = UISpriteCache.Get(isAdmiral ? "rank-3" : "rank-1");
    }
}
