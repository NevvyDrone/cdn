using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Data;
using VRC.SDK3.Image;
using VRC.SDK3.StringLoading;
using VRC.Udon.Common.Interfaces;

/// v1.60.0 REMOTE ADS (NevvyDrone: "set up a repository to load the ad into instead of baking it in"; "remotely configure the
/// script so we can eventually cycle through ads"; "this will be for all my worlds"). Standalone: it needs nothing else from this
/// world, so the same script goes in any of NevvyDrone's worlds.
///
/// VRChat can't make a web address at runtime (a VRCUrl can only be written into the world before upload), so each world has a
/// fixed set of SLOT addresses (https://nevvydrone.github.io/cdn/ads/1.png .. 12.png) and reads one config file
/// (https://nevvydrone.github.io/cdn/ads.json) that says which slots to show, in what order, and for how long:
///
///   { "seconds": 30, "slots": [1, 2],
///     "worlds": { "nevvylemonade": { "seconds": 20, "slots": [3] } } }
///
/// A world uses its own entry under "worlds" (worldKey) if there is one, otherwise the top level. "slots": [] shows only the baked
/// picture. No config (offline, GitHub down, untrusted URLs blocked): it tries slot 1 alone. Until a download arrives, and
/// whenever one fails, the baked picture on the material stays. Each player's game rotates on its own (nothing is synced).
/// Both loaders are rate limited by VRChat to one request every five seconds for the whole world.
/// v1.63.2: each ad is downloaded ONCE and kept, and the board then turns through the kept pictures with no more downloads
/// (it used to download the next ad again on every turn: two 2 MB pictures a minute, for ever). Up to KEEP ads are kept; a
/// list longer than that goes back to downloading each in turn and freeing the one before.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class RemoteAdBoard : UdonSharpBehaviour
{
    [Tooltip("The config file: which slots to show and for how long.")]
    public VRCUrl configUrl;
    [Tooltip("The slot pictures, slot 1 first (ads.json counts from 1).")]
    public VRCUrl[] slotUrls;
    [Tooltip("The boards the ad is shown on (their material's main texture is replaced while a downloaded ad shows).")]
    public Renderer[] screens;
    [Tooltip("This world's name in ads.json's \"worlds\" list.")]
    public string worldKey = "";
    [Tooltip("Seconds per ad when ads.json does not say.")]
    public float defaultSeconds = 30f;

    VRCImageDownloader loader;
    IVRCImageDownload shown;
    IVRCImageDownload coming;
    MaterialPropertyBlock block;
    const int KEEP = 6;                  // 1024 x 1536 pictures kept in memory at most (about 8 MB each with their mipmaps)
    IVRCImageDownload[] held;            // by slot: the pictures already downloaded
    int[] order;
    int at = -1;
    float seconds = 30f;
    bool waiting;

    void Start()
    {
        this.block = new MaterialPropertyBlock();
        this.loader = new VRCImageDownloader();
        this.seconds = Mathf.Max(10f, this.defaultSeconds);
        if (this.configUrl != null && this.configUrl.Get().Length > 0) VRCStringDownloader.LoadUrl(this.configUrl, (IUdonEventReceiver)this);
        else UseOrder(new int[] { 1 });
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        DataToken root;
        if (!VRCJson.TryDeserializeFromJson(result.Result, out root) || root.TokenType != TokenType.DataDictionary)
        {
            Debug.Log("[RemoteAdBoard] ads.json is not readable JSON: showing slot 1.");
            UseOrder(new int[] { 1 });
            return;
        }
        DataDictionary cfg = root.DataDictionary;
        DataToken worlds;
        DataToken mine;
        if (this.worldKey.Length > 0 && cfg.TryGetValue("worlds", TokenType.DataDictionary, out worlds) && worlds.DataDictionary.TryGetValue(this.worldKey, TokenType.DataDictionary, out mine))
            cfg = mine.DataDictionary;
        DataToken secs;
        if (cfg.TryGetValue("seconds", TokenType.Double, out secs)) this.seconds = Mathf.Max(10f, (float)secs.Double);
        DataToken list;
        if (!cfg.TryGetValue("slots", TokenType.DataList, out list)) { UseOrder(new int[] { 1 }); return; }
        DataList l = list.DataList;
        int n = 0;
        int[] picked = new int[l.Count];
        for (int i = 0; i < l.Count; i++)
        {
            DataToken v = l[i];
            if (v.TokenType != TokenType.Double) continue;
            int s = (int)v.Double;
            if (this.slotUrls != null && s >= 1 && s <= this.slotUrls.Length) { picked[n] = s; n++; }
        }
        int[] final = new int[n];
        for (int i = 0; i < n; i++) final[i] = picked[i];
        UseOrder(final);
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        Debug.Log("[RemoteAdBoard] no ads.json (" + result.ErrorCode + " " + result.Error + "): showing slot 1.");
        UseOrder(new int[] { 1 });
    }

    void UseOrder(int[] o)
    {
        this.order = o;
        this.at = -1;
        if (o.Length == 0) { Debug.Log("[RemoteAdBoard] ads.json lists no slots: the baked picture stays."); return; }
        Fetch();
    }

    /// Downloads the next slot in the order (it is shown as soon as it arrives).
    void Fetch()
    {
        if (this.order == null || this.order.Length == 0 || this.waiting) return;
        this.at = (this.at + 1) % this.order.Length;
        int s = this.order[this.at];
        if (this.slotUrls == null || s < 1 || s > this.slotUrls.Length || this.slotUrls[s - 1] == null) return;
        if (this.held != null && this.held[s - 1] != null && this.held[s - 1].Result != null)      // already here: show it, no download
        {
            Put(this.held[s - 1].Result);
            if (this.order.Length > 1) Later();
            return;
        }
        TextureInfo ti = new TextureInfo();
        ti.GenerateMipMaps = true;
        ti.WrapModeU = TextureWrapMode.Clamp;
        ti.WrapModeV = TextureWrapMode.Clamp;
        this.waiting = true;
        this.coming = this.loader.DownloadImage(this.slotUrls[s - 1], null, (IUdonEventReceiver)this, ti);
    }

    public override void OnImageLoadSuccess(IVRCImageDownload result)
    {
        this.waiting = false;
        Texture2D tex = result.Result;
        if (tex == null) { Later(); return; }
        Put(tex);
        int s = this.order != null && this.at >= 0 && this.at < this.order.Length ? this.order[this.at] : 0;
        if (this.order != null && this.order.Length <= KEEP && this.slotUrls != null && s >= 1 && s <= this.slotUrls.Length)
        {
            if (this.held == null) this.held = new IVRCImageDownload[this.slotUrls.Length];
            this.held[s - 1] = result;                                                  // kept: the next time round it is not downloaded again
        }
        else if (this.shown != null && this.shown != result) this.shown.Dispose();      // too many to keep: the one before is freed
        this.shown = result;
        if (this.order.Length > 1) Later();
    }

    public override void OnImageLoadError(IVRCImageDownload result)
    {
        this.waiting = false;
        Debug.Log("[RemoteAdBoard] slot " + (this.at + 1) + " did not load (" + result.ErrorMessage + "): " + (this.order.Length > 1 ? "next one." : "the picture showing stays."));
        if (result != this.shown) result.Dispose();
        if (this.order.Length > 1) SendCustomEventDelayedSeconds("_Next", 6f);
    }

    void Put(Texture2D tex)
    {
        this.block.Clear();
        this.block.SetTexture("_MainTex", tex);
        if (this.screens != null)
            for (int i = 0; i < this.screens.Length; i++) { if (this.screens[i] != null) this.screens[i].SetPropertyBlock(this.block); }
    }

    void Later() { SendCustomEventDelayedSeconds("_Next", this.seconds); }

    public void _Next() { Fetch(); }
}
