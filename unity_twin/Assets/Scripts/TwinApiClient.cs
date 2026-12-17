using System;
using System.Collections;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

namespace AgvTwin
{
    /// <summary>
    /// 轮询 Django 的 GET /api/v1/map/，把快照通过 OnSnapshot 广播出去。
    /// </summary>
    public class TwinApiClient : MonoBehaviour
    {
        [Header("Django 后端地址（末尾不要带 /api）")]
        public string baseUrl = "http://127.0.0.1:8000";
        public float pollInterval = 1.5f;

        public MapPayloadDto Current { get; private set; }
        public event Action<MapPayloadDto> OnSnapshot;
        public event Action<string> OnError;

        private void Start()
        {
            StartCoroutine(PollLoop());
        }

        private IEnumerator PollLoop()
        {
            // 等一帧，保证外部订阅者已经完成 Start。
            yield return null;
            while (true)
            {
                yield return FetchOnce();
                yield return new WaitForSecondsRealtime(Mathf.Max(0.3f, pollInterval));
            }
        }

        private string BuildMapUrl()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            // WebGL 嵌入前端时默认走同源 /api/v1/map/，由 Vite 代理或 Nginx 转发到 Django。
            string trimmed = (baseUrl ?? string.Empty).TrimEnd('/');
            if (string.IsNullOrEmpty(trimmed) ||
                trimmed == "http://127.0.0.1:8000" ||
                trimmed == "http://localhost:8000")
            {
                return "/api/v1/map/";
            }
            return trimmed + "/api/v1/map/";
#else
            return (baseUrl ?? string.Empty).TrimEnd('/') + "/api/v1/map/";
#endif
        }

        public IEnumerator FetchOnce()
        {
            string url = BuildMapUrl();
            UnityWebRequest request = UnityWebRequest.Get(url);
            request.timeout = 5;
            yield return request.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool ok = request.result == UnityWebRequest.Result.Success;
#else
            bool ok = !request.isNetworkError && !request.isHttpError;
#endif
            if (!ok)
            {
                string message = request.error + " (" + url + ")";
                Debug.LogWarning("[TwinApiClient] " + message);
                if (OnError != null) OnError(message);
            }
            else
            {
                try
                {
                    MapPayloadDto payload = JsonConvert.DeserializeObject<MapPayloadDto>(
                        request.downloadHandler.text
                    );
                    if (payload != null)
                    {
                        Current = payload;
                        if (OnSnapshot != null) OnSnapshot(payload);
                    }
                }
                catch (Exception ex)
                {
                    string message = "JSON parse failed: " + ex.Message;
                    Debug.LogWarning("[TwinApiClient] " + message);
                    if (OnError != null) OnError(message);
                }
            }
            request.Dispose();
        }
    }
}