using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Purchasing;
using Unity.Services.Core;

public class IAPManager : MonoSingleton<IAPManager>
{
    public const string PRODUCT_VIP = "vip_month";

    // 일반 상품 — Play Console 상품 ID, 서버 IapProducts와 동일해야 함
    public const string PRODUCT_AP_500 = "ap_500";
    public const string PRODUCT_AP_1000 = "ap_1000";
    public const string PRODUCT_AP_5000 = "ap_5000";
    public const string PRODUCT_AP_10000 = "ap_10000";
    public const string PRODUCT_PERM_HULL_HEALTH = "perm_hull_health";
    public const string PRODUCT_PERM_RESOURCE_X2 = "perm_resource_x2";
    public const string PRODUCT_PERM_REROLL_MAX = "perm_reroll_max";

    public static readonly string[] k_achievementPointProducts = { PRODUCT_AP_500, PRODUCT_AP_1000, PRODUCT_AP_5000, PRODUCT_AP_10000 };
    public static readonly int[] k_achievementPointAmounts = { 500, 1000, 5000, 10000 };
    public static readonly string[] k_permanentProducts = { PRODUCT_PERM_HULL_HEALTH, PRODUCT_PERM_RESOURCE_X2, PRODUCT_PERM_REROLL_MAX };

    public const int k_permHullHealthBonus = 500;  // perm_hull_health — 함선 기본 체력 가산(탐사 전투만)
    public const int k_permRerollMaxBonus = 10;    // perm_reroll_max — 리롤 최대 보유 가산(서버 IapProducts.PERM_REROLL_MAX_BONUS와 동일)

    private IProductService m_productService;
    private IPurchaseService m_purchaseService;

    private Action<bool, string> m_onVipPurchaseComplete;
    private PendingOrder m_pendingOrder;
    private DateTime? m_vipExpiry;          // UTC, null이면 VIP 아님

    private Action<bool, ServerErrorCode> m_onProductPurchaseComplete;              // 상점에서 누른 일반 상품 결제 결과
    private readonly List<PendingOrder> m_deferredProductOrders = new List<PendingOrder>(); // 로그인 전에 재전달된 미완료 결제 — 로그인 후 처리

    protected override void OnInitialize()
    {
        _ = InitializePurchasingAsync();
    }

    private async Task InitializePurchasingAsync()
    {
        try
        {
            await UnityServices.InitializeAsync();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[IAPManager] UGS 초기화 실패: {e.Message}");
        }

        try
        {
            IStoreService storeService = UnityIAPServices.DefaultStore();
            storeService.OnStoreConnected += OnStoreConnected;
            storeService.OnStoreDisconnected += OnStoreDisconnected;
            await storeService.Connect();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[IAPManager] 스토어 연결 실패: {e.Message}");
        }
    }

    private void OnStoreConnected()
    {
        m_productService = UnityIAPServices.DefaultProduct();
        m_productService.OnProductsFetched += OnProductsFetched;
        m_productService.OnProductsFetchFailed += OnProductsFetchFailed;

        m_purchaseService = UnityIAPServices.DefaultPurchase();
        m_purchaseService.OnPurchasePending += OnPurchasePending;
        m_purchaseService.OnPurchaseConfirmed += OnPurchaseConfirmed;
        m_purchaseService.OnPurchaseFailed += OnPurchaseFailed;

        var productDefs = new List<ProductDefinition>
        {
            new ProductDefinition(PRODUCT_VIP, ProductType.Consumable)
        };
        for (int i = 0; i < k_achievementPointProducts.Length; i++)
            productDefs.Add(new ProductDefinition(k_achievementPointProducts[i], ProductType.Consumable));
        // 영구 상품도 스토어에는 소모성으로 등록 — 보유 여부는 서버가 게임 계정별로 판정(비소모성이면 Google 계정당 1회로 막혀 같은 Google 계정의 다른 게임 계정이 못 삼)
        for (int i = 0; i < k_permanentProducts.Length; i++)
            productDefs.Add(new ProductDefinition(k_permanentProducts[i], ProductType.Consumable));
        m_productService.FetchProducts(productDefs);
    }

    private void OnStoreDisconnected(StoreConnectionFailureDescription desc)
    {
        Debug.LogWarning($"[IAPManager] 스토어 연결 끊김: {desc.Message}");
    }

    private void OnProductsFetched(List<Product> products)
    {
        Debug.Log("[IAPManager] IAP 초기화 완료");
    }

    private void OnProductsFetchFailed(ProductFetchFailed failed)
    {
        Debug.LogWarning($"[IAPManager] 상품 조회 실패: {failed.FailureReason}");
    }

    public bool IsStoreReady()
    {
        return m_purchaseService != null;
    }

    public bool IsVipActive()
    {
        if (m_vipExpiry == null) return false;
        return DateTime.UtcNow < m_vipExpiry.Value;
    }

    public int GetVipRemainingDays()
    {
        if (m_vipExpiry == null || IsVipActive() == false) return 0;
        return Mathf.Max(0, (int)(m_vipExpiry.Value - DateTime.UtcNow).TotalDays);
    }

    // 스토어에서 현지화된 가격 문자열 반환 (예: "$4.99", "₩6,500")
    public string GetVipLocalizedPrice()
    {
        return GetLocalizedPrice(PRODUCT_VIP);
    }

    public string GetLocalizedPrice(string productId)
    {
        if (m_productService == null) return string.Empty;
        Product product = m_productService.GetProductById(productId);
        if (product == null) return string.Empty;
        return product.metadata.localizedPriceString;
    }

    // 일반 상품 결제 시작 — 에디터는 스토어 없이 서버("Editor" 플랫폼, 개발/테스트 서버 전용)로 바로 지급 요청
    public void PurchaseProduct(string productId, Action<bool, ServerErrorCode> onComplete)
    {
#if UNITY_EDITOR
        SendProductPurchaseToServer(productId, "", "Editor", null, onComplete);
#else
        if (m_purchaseService == null)
        {
            Debug.LogWarning("[IAPManager] Store 초기화 안 됨");
            InvokeProductCallback(onComplete, false, ServerErrorCode.SUCCESS);
            return;
        }
        Product product = m_productService.GetProductById(productId);
        if (product == null)
        {
            Debug.LogWarning($"[IAPManager] 상품을 찾을 수 없음 productId={productId}");
            InvokeProductCallback(onComplete, false, ServerErrorCode.SUCCESS);
            return;
        }
        m_onProductPurchaseComplete = onComplete;
        m_purchaseService.PurchaseProduct(product);
#endif
    }

    // 로그인 후 호출 — 로그인 전에 재전달돼 보관해 둔 미완료 결제를 서버에 보내 지급/확정
    public void ProcessDeferredProductOrders()
    {
        if (m_deferredProductOrders.Count == 0) return;

        List<PendingOrder> orders = new List<PendingOrder>(m_deferredProductOrders);
        m_deferredProductOrders.Clear();
        for (int i = 0; i < orders.Count; i++)
            HandleProductPendingOrder(orders[i]);
    }

    private string GetOrderProductId(PendingOrder pendingOrder)
    {
        var cartItems = pendingOrder.CartOrdered.Items();
        if (cartItems == null) return null;
        foreach (var item in cartItems)
            return item.Product.definition.id;
        return null;
    }

    private void HandleProductPendingOrder(PendingOrder pendingOrder)
    {
        string productId = GetOrderProductId(pendingOrder);
        if (string.IsNullOrEmpty(productId) == true) return;

        // 로그인 전(앱 시작 직후 재전달)이면 인증이 없어 서버 호출 불가 — 로그인 후 ProcessDeferredProductOrders에서 처리
        bool isLoggedIn = DataManager.Instance != null && DataManager.Instance.m_currentCommander != null;
        if (isLoggedIn == false)
        {
            m_deferredProductOrders.Add(pendingOrder);
            return;
        }

#if UNITY_ANDROID
        string platform = "GooglePlay";
#elif UNITY_IOS
        string platform = "AppleAppStore";
#else
        string platform = "Unknown";
#endif
        Action<bool, ServerErrorCode> onComplete = m_onProductPurchaseComplete;
        m_onProductPurchaseComplete = null;
        SendProductPurchaseToServer(productId, pendingOrder.Info.Receipt, platform, pendingOrder, onComplete);
    }

    private static void InvokeProductCallback(Action<bool, ServerErrorCode> callback, bool ok, ServerErrorCode errorCode)
    {
        if (callback == null) return;
        callback.Invoke(ok, errorCode);
    }

    // 서버 지급 성공 시에만 스토어 결제를 확정 — 실패하면 확정하지 않아 다음 실행 때 재전달되거나(네트워크 오류), 스토어가 자동 환불함(이미 보유 등)
    private void SendProductPurchaseToServer(string productId, string receipt, string platform, PendingOrder pendingOrder, Action<bool, ServerErrorCode> onComplete)
    {
        IapPurchaseRequest request = new IapPurchaseRequest { productId = productId, receipt = receipt, platform = platform };
        NetworkManager.Instance.PurchaseIapProduct(request, response =>
        {
            if (response == null)
            {
                Debug.LogError($"[IAPManager] PurchaseIapProduct 서버 응답 null productId={productId}");
                InvokeProductCallback(onComplete, false, ServerErrorCode.SUCCESS);
                return;
            }

            ServerErrorCode errorCode = (ServerErrorCode)response.errorCode;
            bool ok = errorCode == ServerErrorCode.SUCCESS && response.data != null;
            Debug.Log($"[IAPManager] PurchaseIapProduct 응답 productId={productId} errorCode={errorCode}");
            if (ok == true)
            {
                if (DataManager.Instance.m_currentCommander != null)
                    DataManager.Instance.m_currentCommander.ApplyIapPurchase(response.data);
                // perm_hull_health 구매 즉시 이미 스폰된 내 함선 최대체력에 반영
                bool isHullHealthProduct = productId == PRODUCT_PERM_HULL_HEALTH;
                if (isHullHealthProduct == true && ObjectManager.Instance != null)
                    ObjectManager.Instance.RefreshRewardCardBuffsOnMyFleet();
                if (pendingOrder != null && m_purchaseService != null)
                    m_purchaseService.ConfirmPurchase(pendingOrder);
            }
            InvokeProductCallback(onComplete, ok, errorCode);
        });
    }

    public void SetVipExpiry(string isoExpiry)
    {
        if (string.IsNullOrEmpty(isoExpiry))
        {
            m_vipExpiry = null;
        }
        else if (DateTime.TryParse(isoExpiry, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
            m_vipExpiry = dt.ToUniversalTime();
        else
            m_vipExpiry = null;

        EventManager.TriggerVipStatusChanged();
    }

    public void ApplyVipStatus(VipStatusResponse data)
    {
        if (data == null) return;
        SetVipExpiry(data.isVip ? data.vipExpiry : null);
    }

    public void FetchVipStatus(Action onDone = null)
    {
        NetworkManager.Instance.GetVipStatus(response =>
        {
            if (response != null && response.errorCode == (int)ServerErrorCode.SUCCESS)
                ApplyVipStatus(response.data);
            onDone?.Invoke();
        });
    }

    public void PurchaseVip(Action<bool, string> onComplete)
    {
        if (m_purchaseService == null)
        {
            Debug.LogWarning("[IAPManager] Store 초기화 안 됨");
            onComplete?.Invoke(false, null);
            return;
        }
        Product product = m_productService.GetProductById(PRODUCT_VIP);
        if (product == null)
        {
            Debug.LogWarning("[IAPManager] VIP 상품을 찾을 수 없음");
            onComplete?.Invoke(false, null);
            return;
        }
        m_onVipPurchaseComplete = onComplete;
        m_purchaseService.PurchaseProduct(product);
    }

    // ── IPurchaseService 이벤트 핸들러 ──────────────────────────────────────

    private void OnPurchasePending(PendingOrder pendingOrder)
    {
        bool isVipProduct = false;
        var cartItems = pendingOrder.CartOrdered.Items();
        if (cartItems != null)
        {
            foreach (var item in cartItems)
            {
                if (item.Product.definition.id == PRODUCT_VIP)
                {
                    isVipProduct = true;
                    break;
                }
            }
        }

        if (isVipProduct == false)
        {
            HandleProductPendingOrder(pendingOrder);
            return;
        }

        m_pendingOrder = pendingOrder;
        string receipt = pendingOrder.Info.Receipt;

#if UNITY_EDITOR
        Debug.Log("[IAPManager] 에디터 모드 — 서버 검증 생략, VIP 이번 달 말일 즉시 적용");
        var now = DateTime.UtcNow;
        var endOfMonth = new DateTime(now.Year, now.Month, DateTime.DaysInMonth(now.Year, now.Month), 23, 59, 59, DateTimeKind.Utc);
        SetVipExpiry(endOfMonth.ToString("O"));
        m_purchaseService.ConfirmPurchase(m_pendingOrder);
        m_onVipPurchaseComplete?.Invoke(true, receipt);
        m_onVipPurchaseComplete = null;
        m_pendingOrder = null;
#else
    #if UNITY_ANDROID
        string platform = "GooglePlay";
    #elif UNITY_IOS
        string platform = "AppleAppStore";
    #endif
        var request = new VipPurchaseRequest { receipt = receipt, platform = platform };
        NetworkManager.Instance.PurchaseVip(request, response =>
        {
            if (response == null)
            {
                Debug.LogError("[IAPManager] PurchaseVip 서버 응답 null");
                m_onVipPurchaseComplete?.Invoke(false, null);
                m_onVipPurchaseComplete = null;
                m_pendingOrder = null;
                return;
            }
            string vipExpiry = response.data != null ? response.data.vipExpiry : "null";
            Debug.Log($"[IAPManager] PurchaseVip 응답 errorCode={response.errorCode} vipExpiry={vipExpiry}");
            bool ok = response.errorCode == (int)ServerErrorCode.SUCCESS;
            if (ok == true && response.data != null)
            {
                SetVipExpiry(response.data.vipExpiry);
                m_purchaseService.ConfirmPurchase(m_pendingOrder);
            }
            if (m_onVipPurchaseComplete != null)
                m_onVipPurchaseComplete.Invoke(ok, ok ? receipt : null);
            m_onVipPurchaseComplete = null;
            m_pendingOrder = null;
        });
#endif
    }

    private void OnPurchaseConfirmed(Order order)
    {
        Debug.Log("[IAPManager] 구매 확정 완료");
    }

    private void OnPurchaseFailed(FailedOrder failedOrder)
    {
        Debug.LogWarning($"[IAPManager] 구매 실패: {failedOrder.FailureReason} — {failedOrder.Details}");
        m_onVipPurchaseComplete?.Invoke(false, null);
        m_onVipPurchaseComplete = null;
        m_pendingOrder = null;

        InvokeProductCallback(m_onProductPurchaseComplete, false, ServerErrorCode.SUCCESS);
        m_onProductPurchaseComplete = null;
    }
}
