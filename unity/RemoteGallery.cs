using UdonSharp;
using UnityEngine;
using TMPro;
using VRC.SDKBase;
using VRC.SDK3.Data;
using VRC.SDK3.Image;
using VRC.SDK3.StringLoading;
using VRC.Udon.Common.Interfaces;

/// v1.62.0 A GALLERY FILLED FROM THE WEB (NevvyDrone: "wiring up the museum to pull images and text from github the same
/// repository ... let's set that up"). Standalone, like RemoteAdBoard: it needs nothing else from this world.
///
/// Each canvas is a SLOT with its own fixed address (https://nevvydrone.github.io/cdn/museum/1.png ...: VRChat cannot make an
/// address at runtime). One file says which slots are hung and what their labels say:
///
///   { "worlds": { "nevvylemonade": { "exhibits": [
///       { "slot": 1, "title": "Morning on the river", "by": "A friend", "text": "Oil on canvas, 1998." } ] } } }
///
/// (or "exhibits" at the top level, for every world without an entry of its own). A slot that is not listed is left exactly as
/// it is in the world: a canvas filled by hand in Unity stays. A listed slot's picture replaces what is on its canvas while it
/// is loaded, and its label shows under the frame.
/// SO IT COSTS NOTHING ELSEWHERE: nothing is asked for until you come within `near` metres; VRChat hands over one picture every
/// five seconds, so they fill in one by one; when you have been further than `far` metres for a minute they are all let go
/// (their memory freed) and the canvases are as they were. Each player loads their own; nothing is synced. No Update.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class RemoteGallery : UdonSharpBehaviour
{
    public VRCUrl configUrl;
    public VRCUrl[] slotUrls;            // slot 1 first
    public Renderer[] canvases;          // the same order
    public GameObject[] labels;          // each slot's label card (hidden until its words arrive)
    public TextMeshPro[] labelText;
    public Transform centre;             // the middle of the gallery
    public string worldKey = "";
    public float near = 22f, far = 60f;

    VRCImageDownloader loader;
    IVRCImageDownload[] got;
    MaterialPropertyBlock block;
    bool[] listed;
    string[] caption;
    bool cfgAsked, cfgHere, loaded;
    float awaySince = -1f;

    void Start()
    {
        int n = slotUrls != null ? slotUrls.Length : 0;
        this.got = new IVRCImageDownload[n]; this.listed = new bool[n]; this.caption = new string[n];
        this.block = new MaterialPropertyBlock();
        this.loader = new VRCImageDownloader();
        for (int i = 0; this.labels != null && i < this.labels.Length; i++) { if (this.labels[i] != null) this.labels[i].SetActive(false); }
        SendCustomEventDelayedSeconds("_Tick", 3f);
    }

    public void _Tick()
    {
        SendCustomEventDelayedSeconds("_Tick", 2f);
        VRCPlayerApi me = Networking.LocalPlayer;
        if (!Utilities.IsValid(me) || this.centre == null) return;
        float d2 = (me.GetPosition() - this.centre.position).sqrMagnitude;
        if (d2 < this.near * this.near)
        {
            this.awaySince = -1f;
            if (!this.cfgAsked) { this.cfgAsked = true; if (this.configUrl != null) VRCStringDownloader.LoadUrl(this.configUrl, (IUdonEventReceiver)this); return; }
            if (this.cfgHere && !this.loaded) Hang();
        }
        else if (this.loaded && d2 > this.far * this.far)
        {
            if (this.awaySince < 0f) this.awaySince = Time.time;
            else if (Time.time - this.awaySince > 60f) TakeDown();
        }
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        DataToken root;
        if (!VRCJson.TryDeserializeFromJson(result.Result, out root) || root.TokenType != TokenType.DataDictionary) { Debug.Log("[RemoteGallery] the exhibits file is not readable JSON."); return; }
        DataDictionary cfg = root.DataDictionary;
        DataToken worlds;
        DataToken mine;
        if (this.worldKey.Length > 0 && cfg.TryGetValue("worlds", TokenType.DataDictionary, out worlds) && worlds.DataDictionary.TryGetValue(this.worldKey, TokenType.DataDictionary, out mine))
            cfg = mine.DataDictionary;
        DataToken list;
        if (!cfg.TryGetValue("exhibits", TokenType.DataList, out list)) return;
        DataList l = list.DataList;
        for (int i = 0; i < l.Count; i++)
        {
            DataToken it = l[i];
            if (it.TokenType != TokenType.DataDictionary) continue;
            DataDictionary e = it.DataDictionary;
            DataToken sl;
            if (!e.TryGetValue("slot", TokenType.Double, out sl)) continue;
            int s = (int)sl.Double - 1;
            if (s < 0 || s >= this.listed.Length) continue;
            this.listed[s] = true;
            DataToken v;
            string title = e.TryGetValue("title", TokenType.String, out v) ? v.String : "";
            string by = e.TryGetValue("by", TokenType.String, out v) ? v.String : "";
            string text = e.TryGetValue("text", TokenType.String, out v) ? v.String : "";
            this.caption[s] = (title.Length > 0 ? "<color=#FAD152><b>" + title + "</b></color>" : "")
                + (by.Length > 0 ? (title.Length > 0 ? "\n" : "") + "<size=80%>" + by + "</size>" : "")
                + (text.Length > 0 ? "\n<size=68%>" + text + "</size>" : "");
        }
        this.cfgHere = true;
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        Debug.Log("[RemoteGallery] no exhibits file (" + result.ErrorCode + " " + result.Error + "): the canvases stay as they are.");
        this.cfgAsked = false;      // asked again the next time you come in
    }

    /// Ask for every listed slot's picture (VRChat queues them, one every five seconds).
    void Hang()
    {
        this.loaded = true;
        for (int s = 0; s < this.listed.Length; s++)
        {
            if (!this.listed[s] || this.slotUrls[s] == null || this.got[s] != null) continue;
            TextureInfo ti = new TextureInfo();
            ti.GenerateMipMaps = true;
            ti.WrapModeU = TextureWrapMode.Clamp;
            ti.WrapModeV = TextureWrapMode.Clamp;
            this.got[s] = this.loader.DownloadImage(this.slotUrls[s], null, (IUdonEventReceiver)this, ti);
        }
    }

    int SlotOf(IVRCImageDownload result)
    {
        for (int s = 0; s < this.got.Length; s++) { if (this.got[s] == result) return s; }
        return -1;
    }

    public override void OnImageLoadSuccess(IVRCImageDownload result)
    {
        int s = SlotOf(result);
        if (s < 0 || !this.loaded) { result.Dispose(); return; }
        Texture2D tex = result.Result;
        if (tex == null) return;
        if (this.canvases != null && s < this.canvases.Length && this.canvases[s] != null)
        {
            this.block.Clear();
            this.block.SetTexture("_MainTex", tex);
            this.block.SetColor("_Color", Color.white);      // (a blank canvas is tinted cream: the picture is shown in its own colours)
            this.canvases[s].SetPropertyBlock(this.block);
        }
        if (this.labels != null && s < this.labels.Length && this.labels[s] != null && this.caption[s] != null && this.caption[s].Length > 0)
        {
            if (this.labelText != null && s < this.labelText.Length && this.labelText[s] != null) this.labelText[s].text = this.caption[s];
            this.labels[s].SetActive(true);
        }
    }

    public override void OnImageLoadError(IVRCImageDownload result)
    {
        int s = SlotOf(result);
        Debug.Log("[RemoteGallery] slot " + (s + 1) + " did not load (" + result.ErrorMessage + "): its canvas stays as it is.");
        if (s >= 0) this.got[s] = null;
        result.Dispose();
    }

    /// Everything let go: the pictures' memory is freed and the canvases and labels are as the world has them.
    void TakeDown()
    {
        this.loaded = false; this.awaySince = -1f;
        this.block.Clear();
        for (int s = 0; s < this.got.Length; s++)
        {
            if (this.canvases != null && s < this.canvases.Length && this.canvases[s] != null && this.listed[s]) this.canvases[s].SetPropertyBlock(this.block);
            if (this.labels != null && s < this.labels.Length && this.labels[s] != null) this.labels[s].SetActive(false);
            if (this.got[s] != null) { this.got[s].Dispose(); this.got[s] = null; }
        }
    }
}
