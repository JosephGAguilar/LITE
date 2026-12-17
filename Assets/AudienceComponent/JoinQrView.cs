using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

// shows the "scan to join" qr code on the LED screen, downloaded from the relay server so it always
// matches the relay's real address. retries every few seconds until the relay is reachable.
public class JoinQrView : MonoBehaviour
{
    [Tooltip("Where the relay's web server is. Same computer: http://127.0.0.1:3000. Another computer: http://192.168.x.x:3000")]
    [SerializeField] private string relayAddress = "http://127.0.0.1:3000";
    [SerializeField] private RawImage qrImage;
    [Tooltip("Optional: shows the address in words under the code, for people who can't scan.")]
    [SerializeField] private TMP_Text addressText;
    [Tooltip("Optional line above the address, e.g. 'Scan to vote'.")]
    [SerializeField] private string caption = "";
    [SerializeField] private TMP_Text captionText;
    [SerializeField] private float retrySeconds = 3f;

    // the shape of the relay's join.json response.
    [Serializable] private class JoinInfo { public string url; }

    public bool Loaded { get; private set; }

    // checks setup, hides the image until the code arrives, and starts loading.
    private void Start()
    {
        if (qrImage == null) { Debug.LogError("JoinQrView: assign the QR Image (a Raw Image).", this); enabled = false; return; }
        qrImage.enabled = false;                                 // nothing to show until the real code arrives.
        if (captionText != null) captionText.text = caption;
        Display(false);
        StartCoroutine(Load());
    }

    // fetches the code again, for instance after the relay's address changes.
    public void Reload()
    {
        StopAllCoroutines();
        Loaded = false;
        qrImage.enabled = false;
        Display(false);
        StartCoroutine(Load());
    }

    // downloads the qr image (retrying until it succeeds), then the join address text if needed.
    private IEnumerator Load()
    {
        string root = relayAddress.TrimEnd('/');
        while (!Loaded)
        {
            // fetch the qr code image from the relay.
            using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(root + "/qr.png"))
            {
                request.timeout = 5;
                yield return request.SendWebRequest();

                if (request.result == UnityWebRequest.Result.Success)
                {
                    Texture2D texture = DownloadHandlerTexture.GetContent(request);
                    texture.filterMode = FilterMode.Point;       // hard square edges scan best.
                    texture.wrapMode = TextureWrapMode.Clamp;
                    qrImage.texture = texture;
                    qrImage.enabled = true;
                    Loaded = true;
                    Display(true);
                }
            }
            if (!Loaded) { yield return new WaitForSecondsRealtime(retrySeconds); continue; }

            // fetch the address as text, for people who can't scan.
            if (addressText != null)
            {
                using (UnityWebRequest request = UnityWebRequest.Get(root + "/join.json"))
                {
                    request.timeout = 5;
                    yield return request.SendWebRequest();
                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        JoinInfo info = JsonUtility.FromJson<JoinInfo>(request.downloadHandler.text);
                        if (info != null && !string.IsNullOrEmpty(info.url)) addressText.text = info.url;
                    }
                }
            }
        }
    }

    // clears the address text while no code is shown.
    private void Display(bool on)
    {
        if (addressText != null && !on) addressText.text = string.Empty;
    }
}
