// NetworkManager — 서버 API 호출 관리, 토큰 자동 갱신(401 retry) 포함
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// 서버 요청 정책 — Silent: 대기 UI 없음(하트비트), Read: 조회(0.5초 뒤 스피너, 무응답 시 재시도 팝업), Write: 상태 변경(즉시 입력 차단, 재전송 없음)
public enum ERequestPolicy
{
    Silent,
    Read,
    Write,
}

public class NetworkManager : MonoSingleton<NetworkManager>
{
    #region MonoSingleton ---------------------------------------------------------------
    protected override void OnInitialize()
    {
        m_apiClient = new ApiClient();
        m_apiClient.SetAppVersionCode(GetAppVersionCode());
        m_apiClient.LoadRefreshToken();
        m_apiClient.LoadGuestSecret();
    }
    #endregion

    private ApiClient m_apiClient;
    private UIManager m_uIManager;

    // 동시 401 발생 시 refresh 중복 호출 방지 — 진행 중인 task를 공유
    private Task<ApiResponse<AuthResponse>> m_pendingRefreshTask = null;

    // 요청 대기 UI 상태 — 진행 중 요청 수로 입력 차단막/스피너를 켜고 끔
    private const float k_waitSpinnerDelaySec = 0.5f;
    private int m_pendingReadCount = 0;
    private int m_pendingWriteCount = 0;
    private bool m_isSpinnerDelayElapsed = false;
    private Coroutine m_spinnerDelayCoroutine = null;
    // 씬 전환 후 이전 씬에서 시작된 요청의 완료 처리가 새 씬의 카운트를 건드리지 않도록 구분
    private int m_sceneGeneration = 0;

    private NetworkReachability m_networkStatus;
    private bool m_bConnected = false;

    private bool m_useFirebaseAuth = false;
    private bool m_autoLoginAttempted = false;
    // 2106(리프레시 토큰 재사용 감지) 발생 시 게스트 자동복구 1회성 가드
    private bool m_guestAutoRecoverAttempted = false;

    // 하트비트 간격 (초) — 서버에서 lastOnlineAt 갱신용
    private const float HeartbeatInterval = 30f;
    private bool m_heartbeatStarted = false;
    private int m_heartbeatFailCount = 0;
    private const int HeartbeatMaxFail = 3;
    // 복귀 즉시 하트비트 중복 방지 (OnApplicationPause/OnApplicationFocus 동시 발동 대응)
    private float m_lastResumeHeartbeatTime = -999f;
    private const float ResumeHeartbeatCool = 5f;

    // 인터넷 체크 코루틴 중복 실행 방지 (10초 타이머와의 충돌)
    private bool m_checkingInternetAccess = false;
    // Dev 빌드 서버 선택 팝업: 한 번만 표시
    private bool m_serverSelectShown = false;

    // 시작 시 인터넷/서버 확인 — 느린 모바일 환경(이름 조회 지연 등)에서 한 번 실패로 바로 종료하지 않도록 재시도
    private const int k_connectAttemptCount = 2;
    private const float k_connectRetryDelaySec = 1f;
    private const int k_internetCheckTimeoutSec = 5;

    public void OnChangeScene()
    {
        ResetRequestWaitState();

        if (SceneManager.GetActiveScene().name == "MainScene")
        {
            GameObject.Find("UICanvas")?.TryGetComponent(out m_uIManager);
            m_bConnected = false;
            m_heartbeatStarted = false;
            m_isReturningForUpdate = false;
            m_isReturningForAuthLost = false;
            m_bNetworkPopupShown = false;
            m_checkingInternetAccess = false;
            m_serverSelectShown = false;
            InvokeRepeating(nameof(CheckConnection), 0f, 10f);
        }
        else if (SceneManager.GetActiveScene().name == "SpaceScene")
        {
            GameObject.Find("UICanvas")?.TryGetComponent(out m_uIManager);
        }
        else if (SceneManager.GetActiveScene().name == "LoadingScene")
            GameObject.Find("UICanvas")?.TryGetComponent(out m_uIManager);
    }

    // 로그인 수확 팝업 처리 완료 후 ObjectManager에서 호출
    public void StartHeartbeat()
    {
        m_heartbeatStarted = true;
        m_heartbeatFailCount = 0;
        CancelInvoke(nameof(Heartbeat));
        InvokeRepeating(nameof(Heartbeat), HeartbeatInterval, HeartbeatInterval);
    }

    void CheckConnection()
    {
        if (m_bConnected == true) return;

        m_networkStatus = Application.internetReachability;
        if (m_networkStatus == NetworkReachability.NotReachable)
        {
            m_bConnected = false;
            ShowFatalErrorPopup("Please check your internet connection.\nThe app will close.");
        }
        else
            StartCoroutine(CheckInternetAccess());
    }

    private bool m_bNetworkPopupShown = false;

    private void ShowFatalErrorPopup(string message)
    {
        if (m_bNetworkPopupShown) return;
        m_bNetworkPopupShown = true;

        CancelInvoke(nameof(CheckConnection));

        UIManager.Instance.ShowConfirmPopup(new ConfirmPopupConfig
        {
            message      = message,
            autoCloseSec = 5f,
            onConfirm    = () => {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            },
        });
    }

    // Check if internet is actually working
    IEnumerator CheckInternetAccess()
    {
        if (m_checkingInternetAccess == true) yield break;
        m_checkingInternetAccess = true;

        bool internetReachable = false;
        for (int attempt = 0; attempt < k_connectAttemptCount && internetReachable == false; attempt++)
        {
            if (attempt > 0)
                yield return new WaitForSeconds(k_connectRetryDelaySec);

            using (UnityEngine.Networking.UnityWebRequest request =
                UnityEngine.Networking.UnityWebRequest.Get("https://www.google.com"))
            {
                request.timeout = k_internetCheckTimeoutSec;
                yield return request.SendWebRequest();
                internetReachable = request.result == UnityEngine.Networking.UnityWebRequest.Result.Success;
            }
        }

        if (internetReachable == false)
        {
            m_checkingInternetAccess = false;
            ShowFatalErrorPopup("Please check your internet connection.\nThe app will close.");
            yield break;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (m_serverSelectShown == false)
        {
            m_serverSelectShown = true;
            bool serverChosen = false;
            UIManager.Instance.ShowConfirmPopup(new ConfirmPopupConfig
            {
                message      = "접속할 서버를 선택하세요.",
                cancelText1  = "DEV",
                confirmText1 = "TEST",
                extraText1   = "REAL",
                onCancel = () =>
                {
                    m_apiClient.SetServer(EServerType.Dev);
                    serverChosen = true;
                },
                onConfirm = () =>
                {
                    m_apiClient.SetServer(EServerType.Test);
                    serverChosen = true;
                },
                onExtra = () =>
                {
                    m_apiClient.SetServer(EServerType.Real);
                    serverChosen = true;
                },
            });
            yield return new WaitUntil(() => serverChosen == true);
        }
#endif

        // 서버 체크 — 첫 이름 조회가 느려도 다음 시도는 OS 캐시로 빨라질 수 있어 재시도 후에만 실패로 판정
        bool serverAlive = false;
        for (int attempt = 0; attempt < k_connectAttemptCount && serverAlive == false; attempt++)
        {
            if (attempt > 0)
                yield return new WaitForSeconds(k_connectRetryDelaySec);

            var serverCheckTask = m_apiClient.CheckServerAliveAsync();
            while (!serverCheckTask.IsCompleted)
                yield return null;
            serverAlive = serverCheckTask.Result;
        }

        if (serverAlive == false)
        {
            m_checkingInternetAccess = false;
            ShowFatalErrorPopup("The server is currently unavailable.\nPlease try again later.");
            yield break;
        }
        
        // 버전 체크 + 점검 상태 체크 — 서버 접속 직후, 로그인 전 (한 번의 호출로 처리)
        var serverStatusTask = m_apiClient.CheckServerStatusAsync(GetAppVersionCode());
        while (!serverStatusTask.IsCompleted)
            yield return null;

        if (serverStatusTask.IsFaulted == false && serverStatusTask.Result.errorCode == 0)
        {
            ServerStatusResponse serverStatus = serverStatusTask.Result.data;
            if (serverStatus.updateRequired == true)
            {
                m_checkingInternetAccess = false;
                string message = LocalizationManager.Instance.Get("UIPopupMessage_VersionUpdateMessage", (object)serverStatus.minVersionName);
                string btnText = LocalizationManager.Instance.Get("UIPopupMessage_VersionUpdateButton");
                UIManager.Instance.ShowConfirmPopup(new ConfirmPopupConfig
                {
                    message      = message,
                    confirmText1 = btnText,
                    onConfirm    = () => {
                        Application.OpenURL("market://details?id=com.fidforge.thefirst");
                    },
                });
                yield break;
            }

            bool isMaintenance = serverStatus.working == false;
#if UNITY_EDITOR
            // 에디터는 점검 중에도 접속 허용 — 배포 직후 점검 해제 전에 실서버를 직접 확인하기 위함
            if (isMaintenance == true)
            {
                Debug.LogWarning("[NetworkManager] 서버 점검 중 — 에디터라 점검 안내를 건너뛰고 접속");
                isMaintenance = false;
            }
#endif
            if (isMaintenance == true)
            {
                m_checkingInternetAccess = false;
                string reason           = LocalizationManager.Instance.Get("UIPopupMessage_MaintenanceInProgress");
                string remainingText    = FormatMaintenanceRemainingTime(serverStatus.endTime);
                string remainingLine    = string.IsNullOrEmpty(remainingText) == false
                    ? LocalizationManager.Instance.Get("UIPopupMessage_MaintenanceRemainingTime", (object)remainingText)
                    : "";
                string body = string.IsNullOrEmpty(remainingLine) == false ? $"{reason}\n{remainingLine}" : reason;
                UIManager.Instance.ShowConfirmPopup(new ConfirmPopupConfig
                {
                    message      = body,
                    confirmText1 = LocalizationManager.Instance.Get("ok"),
                    onConfirm    = () => {
#if UNITY_EDITOR
                        UnityEditor.EditorApplication.isPlaying = false;
#else
                        Application.Quit();
#endif
                    },
                });
                yield break;
            }
        }

        if (m_bConnected == false)
        {
            m_bConnected = true;

            if (SceneManager.GetActiveScene().name == "MainScene")
            {
                AutoLogin((response) => {
                    if (response.errorCode == 0 && m_uIManager != null)
                    {
                        UIMain uiMain = m_uIManager as UIMain;
                        if (uiMain != null)
                            uiMain.GetCommanders();
                    }
                    else
                    {
                        // 에러 처리
                        switch ((ServerErrorCode)response.errorCode)
                        {
                            case ServerErrorCode.CLIENT_REFRESH_TOKEN_NULL:
                                UIManager.Instance.ShowPanel("UIPanelLoginType");
                                break;
                            case ServerErrorCode.REFRESH_TOKEN_FAIL_INVALID_TOKEN:
                            case ServerErrorCode.REFRESH_TOKEN_FAIL_EMPTY_TOKEN:
                            case ServerErrorCode.REFRESH_TOKEN_FAIL_ACCOUNT_NOT_FOUND:
                            case ServerErrorCode.HTTP_UNAUTHORIZED_401:
                                // 토큰 삭제 필요
                                m_apiClient.DeleteStoredRefreshToken();
                                UIManager.Instance.ShowPanel("UIPanelLoginType");
                                break;
                            case ServerErrorCode.HTTP_SERVER_ERROR_500:
                            case ServerErrorCode.UNKNOWN_ERROR:
                                // 서버 에러 - 토큰 유지, 로그만 기록
                                Debug.LogWarning($"AutoLogin failed with server error: {response.errorCode}");
                                break;
                            case ServerErrorCode.REFRESH_TOKEN_FAIL_REUSE_DETECTED:
                                TryGuestAutoRecover();
                                break;
                            default:
                                // 기타 에러
                                Debug.LogError($"AutoLogin failed with error: {response.errorCode}");
                                break;
                        }
                    }
                });
            }
            else
            {
                AutoLogin(null);
            }
        }
    }

    // 요청 1회 시도의 결과 전달용 — IEnumerator는 반환값이 없어 홀더로 넘김
    private class RequestAttemptResult<T>
    {
        public ApiResponse<T> response;
        public bool isAuthLost; // 401 후 토큰 갱신이 계정/토큰 무효로 실패 — 서버 DB 초기화 등으로 로그인 상태를 잃음
    }

    // 대기 UI(입력 차단막/스피너) 표시 → 요청 → 무응답이면 안내 팝업(Read는 재시도 선택 가능) → 대기 UI 해제 후 콜백
    private IEnumerator RunAsync<T>(Func<Task<ApiResponse<T>>> taskFunc, System.Action<ApiResponse<T>> onComplete, int maxRetries = 2, ERequestPolicy policy = ERequestPolicy.Write)
    {
        int generation = m_sceneGeneration;
        RequestAttemptResult<T> attemptResult = new RequestAttemptResult<T>();

        BeginRequestWait(policy);
        bool isWaitActive = true;

        while (true)
        {
            attemptResult.response = null;
            attemptResult.isAuthLost = false;
            yield return RunAsyncAttempt(taskFunc, attemptResult, maxRetries);

            bool isNoResponse = attemptResult.response != null && attemptResult.response.errorCode == (int)ServerErrorCode.CLIENT_REQUEST_NO_RESPONSE;
            bool canShowNoResponsePopup = isNoResponse == true && policy != ERequestPolicy.Silent && m_uIManager != null && generation == m_sceneGeneration;
            if (canShowNoResponsePopup == false) break;

            // 안내 팝업이 입력 차단막에 가려지지 않도록 대기 UI를 먼저 내림
            EndRequestWait(policy, generation);
            isWaitActive = false;

            int userChoice = 0; // 0=선택 대기, 1=재시도, 2=닫기
            ShowNoResponsePopup(policy, () => userChoice = 1, () => userChoice = 2);
            while (userChoice == 0 && generation == m_sceneGeneration)
                yield return null;

            bool isRetry = userChoice == 1 && generation == m_sceneGeneration;
            if (isRetry == false) break;

            BeginRequestWait(policy);
            isWaitActive = true;
        }

        if (isWaitActive == true)
            EndRequestWait(policy, generation);

        // 서버가 이 앱 버전을 더 이상 받지 않음 — 호출부 실패 처리(에러 팝업 등) 없이 메인 화면으로 보내 업데이트 안내를 띄움
        bool isUpdateRequired = attemptResult.response != null && attemptResult.response.errorCode == (int)ServerErrorCode.APP_VERSION_FAIL_UPDATE_REQUIRED;
        if (isUpdateRequired == true)
        {
            ReturnToMainSceneForUpdate();
            yield break;
        }

        // 로그인 상태를 잃음 — 호출부 실패 처리 없이 MainScene으로 보내 자동 로그인부터 다시 진행. MainScene에서는 기존 로그인 실패 처리에 맡김(반복 이동 방지)
        bool isInMainScene = SceneManager.GetActiveScene().name == "MainScene";
        if (attemptResult.isAuthLost == true && isInMainScene == false)
        {
            ReturnToMainSceneForAuthLost();
            yield break;
        }

        onComplete?.Invoke(attemptResult.response);
    }

    private bool m_isReturningForAuthLost = false;

    // 여러 요청이 동시에 실패해도 한 번만 이동. MainScene 진입 시 자동 로그인이 다시 돌도록 시도 플래그를 초기화
    private void ReturnToMainSceneForAuthLost()
    {
        if (m_isReturningForAuthLost == true) return;
        m_isReturningForAuthLost = true;

        Debug.LogWarning("[NetworkManager] 토큰 갱신 실패로 로그인 상태를 잃음 — 재접속을 위해 MainScene으로 이동");
        CancelInvoke(nameof(Heartbeat));
        m_heartbeatStarted = false;
        m_heartbeatFailCount = 0;
        m_autoLoginAttempted = false;
        m_guestAutoRecoverAttempted = false;
        LoadingManager.LoadSceneWithLoading("MainScene");
    }

    // 토큰 갱신 실패 중 재로그인이 필요한 코드 — 네트워크 무응답/서버 500은 일시 장애라 제외
    private static bool IsAuthLostErrorCode(ServerErrorCode errorCode)
    {
        switch (errorCode)
        {
            case ServerErrorCode.CLIENT_REFRESH_TOKEN_NULL:
            case ServerErrorCode.HTTP_UNAUTHORIZED_401:
            case ServerErrorCode.REFRESH_TOKEN_FAIL_NULL_TOKEN:
            case ServerErrorCode.REFRESH_TOKEN_FAIL_EMPTY_TOKEN:
            case ServerErrorCode.REFRESH_TOKEN_FAIL_INVALID_TOKEN:
            case ServerErrorCode.REFRESH_TOKEN_FAIL_INVALID_TOKEN2:
            case ServerErrorCode.REFRESH_TOKEN_FAIL_ACCOUNT_NOT_FOUND:
            case ServerErrorCode.REFRESH_TOKEN_FAIL_REUSE_DETECTED:
                return true;
            default:
                return false;
        }
    }

    private bool m_isReturningForUpdate = false;

    // MainScene 진입 시 서버 상태 확인(CheckInternetAccess)이 다시 돌아 업데이트 안내 팝업이 뜸 — 여러 요청이 동시에 거절돼도 한 번만 이동
    private void ReturnToMainSceneForUpdate()
    {
        if (m_isReturningForUpdate == true) return;
        m_isReturningForUpdate = true;

        Debug.LogWarning("[NetworkManager] 서버가 이 앱 버전을 거절 — 업데이트 안내를 위해 MainScene으로 이동");
        CancelInvoke(nameof(Heartbeat));
        m_heartbeatStarted = false;
        m_heartbeatFailCount = 0;
        LoadingManager.LoadSceneWithLoading("MainScene");
    }

    // 401 토큰 갱신 재시도를 포함한 요청 1회 시도
    private IEnumerator RunAsyncAttempt<T>(Func<Task<ApiResponse<T>>> taskFunc, RequestAttemptResult<T> result, int maxRetries)
    {
        int retryCount = 0;
        Task<ApiResponse<T>> task = null;
        ApiResponse<T> response = null;

        while (retryCount <= maxRetries)
        {
            task = taskFunc();
            while (task.IsCompleted == false)
                yield return null;

            if (task.IsFaulted == true)
            {
                // CustomException에서 ErrorCode 추출
                var taskException = task.Exception?.InnerException;
                ServerErrorCode errorCode = ServerErrorCode.UNKNOWN_ERROR;
                if (taskException is CustomException customEx)
                    errorCode = customEx.ErrorCode;

                // HTTP 401 에러이고 재시도 가능한 경우
                if (errorCode == ServerErrorCode.HTTP_UNAUTHORIZED_401 && retryCount < maxRetries)
                {
                    retryCount++;
                    // 동시에 여러 401이 발생해도 refresh는 한 번만 — 진행 중인 task 공유
                    if (m_pendingRefreshTask == null || m_pendingRefreshTask.IsCompleted == true)
                        m_pendingRefreshTask = m_apiClient.RefreshAccessTokenAsync();
                    Task<ApiResponse<AuthResponse>> refreshTask = m_pendingRefreshTask;
                    while (refreshTask.IsCompleted == false)
                        yield return null;

                    if (refreshTask.IsFaulted == true)
                    {
                        Debug.LogError("refreshTask.IsFaulted == true)");
                        var refreshException = refreshTask.Exception?.InnerException;
                        ServerErrorCode refreshErrorCode = ServerErrorCode.UNKNOWN_ERROR;
                        if (refreshException is CustomException refreshCustomEx)
                            refreshErrorCode = refreshCustomEx.ErrorCode;
                        response = ApiResponse<T>.error((int)refreshErrorCode);
                        result.isAuthLost = IsAuthLostErrorCode(refreshErrorCode);
                        break;
                    }

                    if (refreshTask.Result.errorCode != 0)
                    {
                        Debug.LogError("refreshTask.Result.errorCode != 0");
                        response = ApiResponse<T>.error(refreshTask.Result.errorCode);
                        result.isAuthLost = IsAuthLostErrorCode((ServerErrorCode)refreshTask.Result.errorCode);
                        break;
                    }

                    Debug.Log("Token refreshed successfully, retrying original request...");
                    continue; // 재시도
                }

                // 401이 아니거나 재시도 횟수 초과
                response = ApiResponse<T>.error((int)errorCode);
                break;
            }
            else
            {
                response = task.Result ?? ApiResponse<T>.error((int)ServerErrorCode.CLIENT_RUNASYNC_FAIL_UNKONW);
                break;
            }
        }

        result.response = response;
    }

    private void ShowNoResponsePopup(ERequestPolicy policy, System.Action onRetry, System.Action onClose)
    {
        LocalizationManager loc = LocalizationManager.Instance;
        if (policy == ERequestPolicy.Read)
        {
            m_uIManager.ShowConfirmPopup(new ConfirmPopupConfig
            {
                message      = loc.Get("UIPopupMessage_NetworkNoResponseRead"),
                confirmText1 = loc.Get("UI_Retry"),
                cancelText1  = loc.Get("UI_Cancel"),
                onConfirm    = onRetry,
                onCancel     = onClose,
            });
            return;
        }

        m_uIManager.ShowConfirmPopup(new ConfirmPopupConfig
        {
            message   = loc.Get("UIPopupMessage_NetworkNoResponseWrite"),
            onConfirm = onClose,
        });
    }

    // 서버가 요청을 거절했을 때의 공통 실패 안내 — 무응답은 RunAsync가 이미 안내했으므로 건너뜀
    public void ShowRequestFailedPopup(int errorCode)
    {
        if (errorCode == (int)ServerErrorCode.CLIENT_REQUEST_NO_RESPONSE) return;
        if (m_uIManager == null) return;

        m_uIManager.ShowConfirmPopup(new ConfirmPopupConfig
        {
            message = LocalizationManager.Instance.Get("UIPopupMessage_RequestFailed", (object)errorCode),
        });
    }

    // Write는 즉시 입력 차단, 스피너는 첫 요청 시작 후 k_waitSpinnerDelaySec가 지나야 표시 — Silent는 대기 UI 대상 아님
    private void BeginRequestWait(ERequestPolicy policy)
    {
        if (policy == ERequestPolicy.Silent) return;

        int totalBefore = m_pendingReadCount + m_pendingWriteCount;
        if (policy == ERequestPolicy.Write)
            m_pendingWriteCount++;
        else
            m_pendingReadCount++;

        if (totalBefore == 0)
        {
            m_isSpinnerDelayElapsed = false;
            m_spinnerDelayCoroutine = StartCoroutine(Co_SpinnerDelay());
        }
        RefreshRequestWaitUI();
    }

    // generation이 다르면 이전 씬에서 시작된 요청이라 이미 리셋된 카운트를 건드리지 않음
    private void EndRequestWait(ERequestPolicy policy, int generation)
    {
        if (policy == ERequestPolicy.Silent) return;
        if (generation != m_sceneGeneration) return;

        if (policy == ERequestPolicy.Write)
            m_pendingWriteCount = Mathf.Max(0, m_pendingWriteCount - 1);
        else
            m_pendingReadCount = Mathf.Max(0, m_pendingReadCount - 1);

        int totalAfter = m_pendingReadCount + m_pendingWriteCount;
        if (totalAfter == 0)
            StopSpinnerDelay();
        RefreshRequestWaitUI();
    }

    private IEnumerator Co_SpinnerDelay()
    {
        yield return new WaitForSecondsRealtime(k_waitSpinnerDelaySec);
        m_isSpinnerDelayElapsed = true;
        m_spinnerDelayCoroutine = null;
        RefreshRequestWaitUI();
    }

    private void StopSpinnerDelay()
    {
        if (m_spinnerDelayCoroutine != null)
            StopCoroutine(m_spinnerDelayCoroutine);
        m_spinnerDelayCoroutine = null;
        m_isSpinnerDelayElapsed = false;
    }

    private void ResetRequestWaitState()
    {
        m_sceneGeneration++;
        m_pendingReadCount = 0;
        m_pendingWriteCount = 0;
        StopSpinnerDelay();
        RefreshRequestWaitUI();
    }

    private void RefreshRequestWaitUI()
    {
        if (m_uIManager == null) return;

        int totalPending = m_pendingReadCount + m_pendingWriteCount;
        bool blockInput = m_pendingWriteCount > 0;
        bool showSpinner = m_isSpinnerDelayElapsed == true && totalPending > 0;
        m_uIManager.SetNetworkWaitState(blockInput, showSpinner);
    }

    public void Register(string email, string password, System.Action<ApiResponse<string>> onComplete = null)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() =>  m_apiClient.SignUpAsync(email, password), onComplete));
    }

    public void Login(string email, string password, System.Action<ApiResponse<AuthResponse>> onComplete = null)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.LoginAsync(email, password), onComplete));
    }

    public void GoogleLogin(System.Action<ApiResponse<AuthResponse>> onComplete = null)
    {
        if (m_bConnected == false) return;
        if (m_useFirebaseAuth == true)
            GoogleLoginFirebase(onComplete);
        else
            StartCoroutine(GoogleWithIdTokenCoroutine(
                onComplete,
                m_apiClient.GoogleLoginAsync,
                ServerErrorCode.CLIENT_LOGIN_GOOGLE_FAIL_AUTHENTICATION_TIMEOUT,
                ServerErrorCode.CLIENT_LOGIN_GOOGLE_FAIL_EXTRACT_AUTHENTICATION));
    }

    public void GuestLogin(System.Action<ApiResponse<AuthResponse>> onComplete = null)
    {
        if (m_bConnected == false) return;

        // 현재 서버의 저장된 guestId 가져오기, 없으면 새로 생성
        string guestId = m_apiClient.GetGuestId();
        if (string.IsNullOrEmpty(guestId))
        {
            guestId = System.Guid.NewGuid().ToString();
            m_apiClient.SetGuestId(guestId);
        }

        string guestSecret = m_apiClient.GetGuestSecret();
        StartCoroutine(RunAsync(() => m_apiClient.GuestLoginAsync(guestId, guestSecret), onComplete));
    }

    // UIPanelSettings 등에서 unlink-google 응답으로 받은 secret을 저장할 때 사용
    public void SetGuestSecret(string secret)
    {
        m_apiClient.SetGuestSecret(secret);
    }

    // UIPanelSettings 등에서 unlink-google 응답으로 받은 guestId를 현재 서버 키로 저장할 때 사용
    public void SetGuestId(string guestId)
    {
        m_apiClient.SetGuestId(guestId);
    }

    // 현재 로그인된 계정에 구글 계정 연동 — 성공 시 서버가 계정의 게스트 자격증명을 지우는 것과 대칭으로 로컬 게스트 정보도 지운다
    public void LinkGoogle(System.Action<ApiResponse<AuthResponse>> onComplete = null)
    {
        if (m_bConnected == false) return;
        StartCoroutine(GoogleWithIdTokenCoroutine(
            (response) => {
                if (response.errorCode == 0)
                {
                    m_apiClient.ClearGuestId();
                    m_apiClient.ClearGuestSecret();
                }
                if (onComplete != null)
                    onComplete(response);
            },
            m_apiClient.LinkGoogleAsync,
            ServerErrorCode.CLIENT_LOGIN_GOOGLE_FAIL_AUTHENTICATION_TIMEOUT,
            ServerErrorCode.CLIENT_LOGIN_GOOGLE_FAIL_EXTRACT_AUTHENTICATION));
    }

    // 구글 연동 해제 — 성공 시 guestId를 PlayerPrefs에 저장
    public void UnlinkGoogle(Action<ApiResponse<UnlinkGoogleResponse>> onComplete = null)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.UnlinkGoogleAsync(), onComplete));
    }

    private void GoogleLoginFirebase(System.Action<ApiResponse<AuthResponse>> onComplete = null)
    {
        // FirebaseAuthManager.Instance.SignInWithGPGS(
        //     (firebaseIdToken) =>
        //     {
        //         StartCoroutine(RunAsync(async () => {
        //             try
        //             {
        //                 var response = await m_apiClient.GoogleLoginAsync(firebaseIdToken);
        //                 if (response.errorCode == 0)
        //                 {
        //                     m_apiClient.SetAccessToken(response.data.accessToken);
        //                     m_refreshToken = response.data.refreshToken;
        //                     PlayerPrefs.SetString("RefreshToken", m_refreshToken);
        //                     PlayerPrefs.Save();
        //                 }
        //                 return response;
        //             }
        //             catch (Exception e)
        //             {
        //                 return ApiResponse<AuthResponse>.error((int)ServerErrorCode.UNKNOWN_ERROR, e.Message);
        //             }
        //         }, onComplete));
        //     },
        //     () =>
        //     {
        //         onComplete?.Invoke(ApiResponse<AuthResponse>.error((int)ServerErrorCode.UNKNOWN_ERROR, "Firebase authentication failed"));
        //     }
        // );
    }

    // Google idToken 획득 후 지정된 API 호출 — 로그인/연동 공용
    private IEnumerator GoogleWithIdTokenCoroutine(
        Action<ApiResponse<AuthResponse>> onComplete,
        Func<string, Task<ApiResponse<AuthResponse>>> apiCall,
        ServerErrorCode timeoutError,
        ServerErrorCode extractError)
    {
        string idToken = null;
        int tokenError = 0;
        yield return StartCoroutine(GetGoogleIdTokenCoroutine(
            (token, err) => { idToken = token; tokenError = err; },
            timeoutError,
            extractError));

        if (tokenError != 0)
        {
            onComplete?.Invoke(ApiResponse<AuthResponse>.error(tokenError));
            yield break;
        }

        yield return StartCoroutine(RunAsync(() => apiCall(idToken), onComplete));
    }

    // Google idToken 획득 공통 헬퍼 — PC: 시스템 브라우저, Mobile: 네이티브 Google Sign-In
    private IEnumerator GetGoogleIdTokenCoroutine(
        Action<string, int> onTokenResult,
        ServerErrorCode timeoutError,
        ServerErrorCode extractError)
    {
#if UNITY_EDITOR || UNITY_STANDALONE
        yield return StartCoroutine(GetGoogleIdTokenForPCCoroutine(onTokenResult, timeoutError, extractError));
#else
        bool done = false;
        string resultToken = null;
        int resultErr = 0;

        GoogleSignInBridge.Instance.RequestSignIn(
            (token) => { resultToken = token; done = true; },
            (error) => { resultErr = (int)extractError; done = true; }
        );

        float elapsed = 0f;
        while (done == false && elapsed < 120f)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }

        if (done == false)
        {
            Debug.LogError("[Google SignIn] Timeout");
            onTokenResult(null, (int)timeoutError);
            yield break;
        }

        if (string.IsNullOrEmpty(resultToken))
        {
            onTokenResult(null, resultErr);
            yield break;
        }

        onTokenResult(resultToken, 0);
#endif
    }

#if UNITY_EDITOR || UNITY_STANDALONE
    // PC: 시스템 브라우저 + HttpListener
    // fragment(#)는 서버로 전달되지 않으므로, JS로 /token?id_token=... 으로 재리다이렉트
    private IEnumerator GetGoogleIdTokenForPCCoroutine(
        Action<string, int> onTokenResult,
        ServerErrorCode timeoutError,
        ServerErrorCode extractError)
    {
        const int port = 5678;
        string idToken = null;
        bool done = false;

        var listener = new System.Net.HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");

        try { listener.Start(); }
        catch (Exception e)
        {
            Debug.LogError($"[Google OAuth PC] HttpListener 시작 실패: {e.Message}");
            onTokenResult(null, (int)extractError);
            yield break;
        }

        // 시스템 브라우저로 구글 로그인 열기
        string clientId = "527468162306-m77vtlkevpa42hf41arcodjmcio5fs85.apps.googleusercontent.com";
        string redirectUri = $"http://localhost:{port}/auth";
        string nonce = Guid.NewGuid().ToString("N");
        string authUrl =
            "https://accounts.google.com/o/oauth2/v2/auth" +
            "?client_id=" + clientId +
            "&redirect_uri=" + Uri.EscapeDataString(redirectUri) +
            "&response_type=id_token" +
            "&scope=openid%20email%20profile" +
            "&nonce=" + nonce;

        Application.OpenURL(authUrl);
        Debug.Log("[Google OAuth PC] 브라우저 열기: " + authUrl);

        // 백그라운드에서 두 번의 요청 처리
        Task.Run(async () =>
        {
            try
            {
                // 1st: /auth#id_token=... → fragment를 query로 재리다이렉트하는 HTML 반환
                var ctx = await listener.GetContextAsync();
                byte[] html = System.Text.Encoding.UTF8.GetBytes(
                    "<html><body><script>" +
                    "window.location.href='/token?' + window.location.hash.substring(1);" +
                    "</script>잠시만 기다려주세요...</body></html>");
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.ContentLength64 = html.Length;
                await ctx.Response.OutputStream.WriteAsync(html, 0, html.Length);
                ctx.Response.Close();

                // 2nd: /token?id_token=... → 토큰 추출
                ctx = await listener.GetContextAsync();
                idToken = ctx.Request.QueryString["id_token"];
                byte[] closeHtml = System.Text.Encoding.UTF8.GetBytes(
                    "<html><body><h3>로그인 완료. 게임으로 돌아가세요.</h3></body></html>");
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.ContentLength64 = closeHtml.Length;
                await ctx.Response.OutputStream.WriteAsync(closeHtml, 0, closeHtml.Length);
                ctx.Response.Close();
            }
            catch (Exception e)
            {
                if (listener.IsListening)
                    Debug.LogError($"[Google OAuth PC] 리스너 에러: {e.Message}");
            }
            finally { done = true; }
        });

        // 최대 5분 대기
        float elapsed = 0f;
        while (done == false && elapsed < 300f)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }

        if (listener.IsListening)
            listener.Stop();

        if (done == false)
        {
            Debug.LogError("[Google OAuth PC] Timeout");
            onTokenResult(null, (int)timeoutError);
            yield break;
        }

        if (string.IsNullOrEmpty(idToken))
        {
            Debug.LogError("[Google OAuth PC] idToken 추출 실패");
            onTokenResult(null, (int)extractError);
            yield break;
        }

        onTokenResult(idToken, 0);
    }
#endif


    public void CreateCommander(string name, System.Action<ApiResponse<CommanderResponse>> onComplete = null)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() =>  m_apiClient.CreateCommanderAsync(name), onComplete));
    }

    public void GetCommanders(System.Action<ApiResponse<System.Collections.Generic.List<CommanderResponse>>> onComplete = null)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() =>  m_apiClient.GetAllCommandersAsync(), onComplete, policy: ERequestPolicy.Read));
    }

    public void SelectCommander(long commanderId, System.Action<ApiResponse<AuthResponse>> onComplete = null)
    {
        if (m_bConnected == false) return;
        // SelectCommander는 단순히 선택만 하는 게 아니라, commanderId가 포함된 새로운 토큰을 받기 위한 API
        StartCoroutine(RunAsync(() => m_apiClient.SelectCommanderAsync(commanderId), onComplete));
    }

    public void ValidateCommanderName(string name, Action<ApiResponse<bool>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.ValidateCommanderNameAsync(name), onComplete, policy: ERequestPolicy.Read));
    }

    public void RenameCommander(CommanderRenameRequest request, Action<ApiResponse<CommanderRenameResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.RenameCommanderAsync(request), onComplete));
    }

    public void RedeemCode(RedeemCodeRequest request, Action<ApiResponse<RedeemCodeResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.RedeemCodeAsync(request), onComplete));
    }

    public void ChangeTacticOptions(ChangeTacticOptionsRequest request, System.Action<ApiResponse<ChangeTacticOptionsResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.ChangeTacticOptionsAsync(request), onComplete));
    }



    public void PlaceFleetShip(FleetPlaceShipRequest request, System.Action<ApiResponse<string>> onComplete = null)
    {
        // 호출부가 응답 콜백에서 팝업을 닫고 로컬 편성을 바꾸므로, 연결이 없어도 콜백을 호출해 UI가 멈추지 않게 함
        if (m_bConnected == false)
        {
            if (onComplete != null)
                onComplete(ApiResponse<string>.error((int)ServerErrorCode.CLIENT_REQUEST_NO_RESPONSE));
            return;
        }
        StartCoroutine(RunAsync(() => m_apiClient.PlaceFleetShipAsync(request), onComplete));
    }

    public void SetFleetShipFront(FleetSetFrontRequest request)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.SetFleetShipFrontAsync(request), null));
    }

    public void RemoveFleetShip(FleetRemoveShipRequest request, System.Action<ApiResponse<string>> onComplete = null)
    {
        // 호출부가 응답 콜백에서 로컬 편성을 비우므로, 연결이 없어도 콜백을 호출해 UI가 멈추지 않게 함
        if (m_bConnected == false)
        {
            if (onComplete != null)
                onComplete(ApiResponse<string>.error((int)ServerErrorCode.CLIENT_REQUEST_NO_RESPONSE));
            return;
        }
        StartCoroutine(RunAsync(() => m_apiClient.RemoveFleetShipAsync(request), onComplete));
    }

    public void SetModule(SetModuleRequest request, System.Action<ApiResponse<SetModuleResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.SetModuleAsync(request), onComplete));
    }

    public void UnlockHull(UnlockHullRequest request, System.Action<ApiResponse<UnlockHullResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.UnlockHullAsync(request), onComplete));
    }

    public void UpgradeArchetypeModule(UpgradeArchetypeModuleRequest request, System.Action<ApiResponse<UpgradeArchetypeModuleResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.UpgradeArchetypeModuleAsync(request), onComplete));
    }

    public void GetAchievementList(GetAchievementListRequest request, System.Action<ApiResponse<GetAchievementListResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.GetAchievementListAsync(request), onComplete, policy: ERequestPolicy.Read));
    }

    public void ClaimAchievement(ClaimAchievementRequest request, System.Action<ApiResponse<ClaimAchievementResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.ClaimAchievementAsync(request), onComplete));
    }

    public void ClaimAllAchievements(ClaimAllAchievementsRequest request, System.Action<ApiResponse<ClaimAllAchievementsResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.ClaimAllAchievementsAsync(request), onComplete));
    }

    public void GetDailyAchievementList(GetDailyAchievementListRequest request, System.Action<ApiResponse<GetDailyAchievementListResponse>> onComplete, ERequestPolicy policy = ERequestPolicy.Read)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.GetDailyAchievementListAsync(request), onComplete, policy: policy));
    }

    public void ClaimDailyAchievement(ClaimDailyAchievementRequest request, System.Action<ApiResponse<ClaimDailyAchievementResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.ClaimDailyAchievementAsync(request), onComplete));
    }

    public void ClaimAllDailyAchievements(ClaimAllDailyAchievementsRequest request, System.Action<ApiResponse<ClaimAllDailyAchievementsResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.ClaimAllDailyAchievementsAsync(request), onComplete));
    }

    // public void GetFleetStats(FleetStatsRequest request, System.Action<ApiResponse<FleetStatsResponse>> onComplete)
    // {
    //     if (m_bConnected == false) return;
    //     StartCoroutine(RunAsync(() => m_apiClient.GetFleetStatsAsync(request), onComplete));
    // }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public void ExecuteDevCommand(string command, string[] parameters, System.Action<ApiResponse<string>> onComplete = null)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.ExecuteDevCommandAsync(command, parameters), onComplete));
    }
#endif


    public void AutoLogin(System.Action<ApiResponse<AuthResponse>> onComplete = null)
    {
        if (m_autoLoginAttempted == true) return;
        m_autoLoginAttempted = true;
        StartCoroutine(RunAsync(() => m_apiClient.RefreshAccessTokenAsync(), onComplete));
    }

    public void Logout()
    {
        m_apiClient.ClearTokens();
        m_apiClient.ClearGuestSecret();
        m_autoLoginAttempted = false;
        m_guestAutoRecoverAttempted = false;

        // 게스트 ID 삭제 - 재로그인 시 새 계정으로 시작되도록
        m_apiClient.ClearGuestId();
    }

    // 리프레시 토큰 재사용 감지(2106) 시 앱 재시작과 동일한 결과를 자동으로 재현 — 로컬에 게스트 자격증명이 있을 때만 시도
    private void TryGuestAutoRecover()
    {
        if (m_guestAutoRecoverAttempted == true) return;
        m_guestAutoRecoverAttempted = true;

        string guestId = m_apiClient.GetGuestId();
        string guestSecret = m_apiClient.GetGuestSecret();
        if (string.IsNullOrEmpty(guestId) == true || string.IsNullOrEmpty(guestSecret) == true)
        {
            m_apiClient.DeleteStoredRefreshToken();
            UIManager.Instance.ShowPanel("UIPanelLoginType");
            return;
        }

        m_apiClient.ClearTokens();
        StartCoroutine(RunAsync(() => m_apiClient.GuestLoginAsync(guestId, guestSecret), (response) => {
            if (response.errorCode == 0 && m_uIManager != null)
            {
                UIMain uiMain = m_uIManager as UIMain;
                if (uiMain != null)
                    uiMain.GetCommanders();
            }
            else
            {
                m_apiClient.DeleteStoredRefreshToken();
                UIManager.Instance.ShowPanel("UIPanelLoginType");
            }
        }));
    }

    // 서버 측 리프레시 토큰 세션을 먼저 폐기한 뒤 로컬 토큰을 정리. 서버 호출 실패해도 로컬 로그아웃은 항상 진행
    public void LogoutFromServer(System.Action onComplete = null)
    {
        if (m_bConnected == false)
        {
            Logout();
            onComplete?.Invoke();
            return;
        }

        StartCoroutine(RunAsync(() => m_apiClient.LogoutAsync(), (response) =>
        {
            Logout();
            onComplete?.Invoke();
        }));
    }

    public void DeleteAccount(System.Action<ApiResponse<string>> onComplete = null)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.DeleteAccountAsync(), onComplete));
    }

    public void PvpClaimSeasonReward(System.Action<ApiResponse<PvpClaimSeasonRewardResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.PvpClaimSeasonRewardAsync(), onComplete));
    }

    public void EnterExplorationCell(EnterExplorationCellRequest request, System.Action<ApiResponse<EnterExplorationCellResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.EnterExplorationCellAsync(request), onComplete));
    }

    public void ClearExplorationCell(ClearExplorationCellRequest request, System.Action<ApiResponse<ClearExplorationCellResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.ClearExplorationCellAsync(request), onComplete));
    }

    public void MoveToExplorationCell(MoveToExplorationCellRequest request, System.Action<ApiResponse<MoveToExplorationCellResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.MoveToExplorationCellAsync(request), onComplete));
    }

    public void GetRewardCardShop(GetRewardCardShopRequest request, System.Action<ApiResponse<GetRewardCardShopResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.GetRewardCardShopAsync(request), onComplete));
    }

    public void PurchaseRewardCard(PurchaseRewardCardRequest request, System.Action<ApiResponse<PurchaseRewardCardResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.PurchaseRewardCardAsync(request), onComplete));
    }

    public void SelectTreasureReward(SelectTreasureRewardRequest request, System.Action<ApiResponse<SelectTreasureRewardResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.SelectTreasureRewardAsync(request), onComplete));
    }

    public void CloseRewardCardPopup(CloseRewardCardPopupRequest request, System.Action<ApiResponse<CloseRewardCardPopupResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.CloseRewardCardPopupAsync(request), onComplete));
    }

    public void RerollRewardCard(RerollRewardCardRequest request, System.Action<ApiResponse<RerollRewardCardResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.RerollRewardCardAsync(request), onComplete));
    }

    public void WatchAdForRewardCardRerollCharge(WatchAdForRewardCardRerollChargeRequest request, System.Action<ApiResponse<WatchAdForRewardCardRerollChargeResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.WatchAdForRewardCardRerollChargeAsync(request), onComplete));
    }

    public void GetActiveZoneRunProgress(GetActiveZoneRunProgressRequest request, System.Action<ApiResponse<GetActiveZoneRunProgressResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.GetActiveZoneRunProgressAsync(request), onComplete, policy: ERequestPolicy.Read));
    }

    public void EscapeExplorationZone(EscapeExplorationZoneRequest request, System.Action<ApiResponse<EscapeExplorationZoneResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.EscapeExplorationZoneAsync(request), onComplete));
    }

    public void AbandonZoneRun(AbandonZoneRunRequest request, System.Action<ApiResponse<AbandonZoneRunResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.AbandonZoneRunAsync(request), onComplete));
    }

    public void ChargeResource(ChargeResourceRequest request, System.Action<ApiResponse<ChargeResourceResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.ChargeResourceAsync(request), onComplete));
    }

    public void PurchaseVip(VipPurchaseRequest request, System.Action<ApiResponse<VipStatusResponse>> onComplete)
    {
        StartCoroutine(RunAsync(() => m_apiClient.PurchaseVipAsync(request), onComplete));
    }

    public void PurchaseIapProduct(IapPurchaseRequest request, System.Action<ApiResponse<IapPurchaseResponse>> onComplete)
    {
        StartCoroutine(RunAsync(() => m_apiClient.PurchaseIapProductAsync(request), onComplete));
    }

    public void GetVipStatus(System.Action<ApiResponse<VipStatusResponse>> onComplete)
    {
        StartCoroutine(RunAsync(() => m_apiClient.GetVipStatusAsync(), onComplete, policy: ERequestPolicy.Read));
    }

    public void ClaimVipDailyReward(int day, bool claimVip, System.Action<ApiResponse<DailyClaimResponse>> onComplete)
    {
        StartCoroutine(RunAsync(() => m_apiClient.ClaimVipDailyRewardAsync(day, claimVip), onComplete));
    }

    public void GetDailyBonusStatus(System.Action<ApiResponse<DailyBonusStatusResponse>> onComplete)
    {
        StartCoroutine(RunAsync(() => m_apiClient.GetDailyBonusStatusAsync(), onComplete, policy: ERequestPolicy.Read));
    }

    // 활성 공지 전체 + 항목별 읽음 여부
    public void GetNoticeList(System.Action<ApiResponse<NoticeResponse>> onComplete)
    {
        StartCoroutine(RunAsync(() => m_apiClient.GetNoticeListAsync(), onComplete, policy: ERequestPolicy.Read));
    }

    // 본문을 열었을 때 읽음 처리 — 실패해도 레드닷이 남을 뿐이라 실패 팝업 없이 조용히 처리
    public void MarkNoticeRead(NoticeReadRequest request, System.Action<ApiResponse<NoticeReadResponse>> onComplete)
    {
        StartCoroutine(RunAsync(() => m_apiClient.MarkNoticeReadAsync(request), onComplete, policy: ERequestPolicy.Silent));
    }

#if UNITY_EDITOR
    public void DebugForceVip(System.Action<ApiResponse<VipStatusResponse>> onComplete)
    {
        StartCoroutine(RunAsync(() => m_apiClient.DebugForceVipAsync(), onComplete));
    }
#endif

    public void Heartbeat()
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.HeartbeatAsync(), OnHeartbeatResponse, policy: ERequestPolicy.Silent));
    }

    // 앱 복귀 즉시 발송 — OnApplicationPause(false)/OnApplicationFocus(true) 중복 방지 쿨다운 포함
    private void HeartbeatOnResume()
    {
        if (m_heartbeatStarted == false) return;
        if (Time.realtimeSinceStartup - m_lastResumeHeartbeatTime < ResumeHeartbeatCool) return;
        m_lastResumeHeartbeatTime = Time.realtimeSinceStartup;
        Heartbeat();
    }

    private void OnHeartbeatResponse(ApiResponse<HeartbeatResponse> response)
    {
        if (response.errorCode == 0)
        {
            m_heartbeatFailCount = 0;
            return;
        }

        m_heartbeatFailCount++;
        Debug.LogWarning($"Heartbeat failed ({m_heartbeatFailCount}/{HeartbeatMaxFail}) errorCode={response.errorCode}");

        if (m_heartbeatFailCount >= HeartbeatMaxFail)
        {
            Debug.LogError("Heartbeat max failures reached. Returning to MainScene.");
            CancelInvoke(nameof(Heartbeat));
            m_heartbeatStarted = false;
            m_heartbeatFailCount = 0;
            // MainScene 진입 시 자동 로그인이 다시 돌도록 시도 플래그 초기화
            m_autoLoginAttempted = false;
            m_guestAutoRecoverAttempted = false;
            LoadingManager.LoadSceneWithLoading("MainScene");
        }
    }

    // 백그라운드 전환 시 하트비트 중단, 복귀 시 재개 (StartHeartbeat 이후에만 동작)
    private void OnApplicationPause(bool pauseStatus)
    {
        //Debug.Log($"NetworkManager/OnApplicationPause ({pauseStatus})");
        if (pauseStatus)
        {
            if (m_heartbeatStarted) Heartbeat(); // 백그라운드 직전 하트비트 전송
            CancelInvoke(nameof(Heartbeat));
        }
        else
        {
            CancelInvoke(nameof(Heartbeat));
            HeartbeatOnResume(); // 복귀 즉시 발송
            InvokeRepeating(nameof(Heartbeat), HeartbeatInterval, HeartbeatInterval);
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        // OnApplicationPause가 누락되는 경우 보완
        if (hasFocus) HeartbeatOnResume();
    }

    // PvP API — 함선 시스템 대격변으로 주석처리됐던 것을 UIPanelRank 1단계 구현에 맞춰 복원(ApiClient 쪽은 계속 활성 상태였음)
    public void PvpList(PvpListRequest request, System.Action<ApiResponse<PvpListResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.PvpListAsync(request), onComplete, policy: ERequestPolicy.Read));
    }

    public void PvpRefresh(PvpRefreshRequest request, System.Action<ApiResponse<PvpRefreshResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.PvpRefreshAsync(request), onComplete));
    }

    public void PvpOpponentDetail(PvpOpponentDetailRequest request, System.Action<ApiResponse<PvpOpponentDetailResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.PvpOpponentDetailAsync(request), onComplete));
    }

    public void PvpBattleStart(PvpBattleStartRequest request, System.Action<ApiResponse<PvpBattleStartResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.PvpBattleStartAsync(request), onComplete));
    }

    public void PvpBattleResult(PvpBattleResultRequest request, System.Action<ApiResponse<PvpBattleResultResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.PvpBattleResultAsync(request), onComplete));
    }

    public void PvpRanking(PvpRankingRequest request, System.Action<ApiResponse<PvpRankingResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.PvpRankingAsync(request), onComplete, policy: ERequestPolicy.Read));
    }

    public void PvpMyRank(PvpMyRankRequest request, System.Action<ApiResponse<PvpMyRankResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.PvpMyRankAsync(request), onComplete, policy: ERequestPolicy.Read));
    }

    public void ZoneRanking(ZoneRankingRequest request, System.Action<ApiResponse<ZoneRankingResponse>> onComplete)
    {
        if (m_bConnected == false) return;
        StartCoroutine(RunAsync(() => m_apiClient.ZoneRankingAsync(request), onComplete, policy: ERequestPolicy.Read));
    }

    public ApiClient GetApiClient()
    {
        return m_apiClient;
    }

    private int GetAppVersionCode()
    {
#if UNITY_EDITOR
        return int.MaxValue;
#elif UNITY_ANDROID
        var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
        var context     = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
        var pkgManager  = context.Call<AndroidJavaObject>("getPackageManager");
        string pkgName  = context.Call<string>("getPackageName");
        var pkgInfo     = pkgManager.Call<AndroidJavaObject>("getPackageInfo", pkgName, 0);
        int versionCode = pkgInfo.Get<int>("versionCode");
        return versionCode;
#else
        return 0;
#endif
    }

    // 서버에서 내려준 점검 종료 시각(UTC ISO8601)과 현재 시각의 차이를 "HH:mm" 남은 시간으로 변환
    private string FormatMaintenanceRemainingTime(string endTimeUtc)
    {
        if (string.IsNullOrEmpty(endTimeUtc) == true) return "";

        DateTime parsedEndUtc;
        bool parsed = DateTime.TryParse(endTimeUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out parsedEndUtc);
        if (parsed == false) return "";

        TimeSpan remaining = parsedEndUtc.ToUniversalTime() - DateTime.UtcNow;
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;

        int totalHours = (int)remaining.TotalHours;
        int minutes    = remaining.Minutes;
        return $"{totalHours:D2}:{minutes:D2}";
    }
}
