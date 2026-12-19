#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using Ois.RoomPreview.Scanning;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Kind = Ois.RoomPreview.MeasuredIcon.Kind;

namespace Ois.RoomPreview
{
    internal sealed class ElevationDrag : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler, IEndDragHandler, ICancelHandler
    {
        internal ScanSimulator Simulation;
        internal RectTransform Thumb;
        int? pointer;
        float startY, bias;
        public void OnPointerDown(PointerEventData e)
        {
            if (pointer.HasValue || e.button!=PointerEventData.InputButton.Left) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform,
                e.position,e.pressEventCamera,out var start)) return;
            pointer=e.pointerId;
            startY=start.y;
            bias=Mathf.Abs(startY)>=65 ? Mathf.Sign(startY)*66 : 0;
            Thumb.anchoredPosition=Vector2.up*bias;
        }
        public void OnDrag(PointerEventData e)
        {
            if (pointer!=e.pointerId || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                (RectTransform)transform,e.position,e.pressEventCamera,out var now)) return;
            float y=Mathf.Clamp(bias+now.y-startY,-66,66);
            Simulation.Level((y-Thumb.anchoredPosition.y)/200);
            Thumb.anchoredPosition=Vector2.up*y;
        }
        void Update() => Advance(Time.unscaledDeltaTime);
        internal void Advance(float seconds)
        {
            if (!pointer.HasValue) return;
            float y=Thumb.anchoredPosition.y;
            if (Mathf.Abs(y)>=65) Simulation.Level(Mathf.Sign(y)*.36f*seconds);
        }
        void Release()
        {
            pointer=null;
            if (Thumb) Thumb.anchoredPosition=Vector2.zero;
        }
        public void OnPointerUp(PointerEventData e) { if (pointer==e.pointerId) Release(); }
        public void OnEndDrag(PointerEventData e) => OnPointerUp(e);
        public void OnCancel(BaseEventData e) => Release();
        void OnApplicationFocus(bool focused) { if (!focused) Release(); }
        void OnDisable() => Release();
    }

    public sealed partial class MeasuredOverlay
    {
        void ShowScannerPreview()
        {
            StopScan();
            Clear(layout);
            scroll = null;
            layout = Place(safe,"Scanner preview",Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero);
            var scene = Place(layout,"Virtual room",Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero);
            scene.gameObject.AddComponent<RectMask2D>();
            var sim = Place(scene,"Camera",Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero).gameObject.AddComponent<ScanSimulator>();
            var nav = Top(layout,"Scan navigation",0,50);
            Fill(nav,new Color(1,1,1,.85f),true);
            Tool(Left(nav,"Exit preview",6,3,44,44),Kind.BackChevron,()=>Show(Page.Scan),bare:true);
            Label(nav,"Scan room",0,50,16,Ink,true,center:true);
            var info=Right(nav,"Replay guide",65,3,44,44);
            bool replay=true;
            Label(info,"i",0,44,18,Accent,true,center:true);
            var center=Vector2.one*.5f;
            var done=Right(nav,"Finish preview",5,3,59,44);
            Control(done,()=>
            {
                if (sim.Editing) { Prompt("Confirm or cancel the edit first.",null); return; }
                if (!sim.Closed) { Prompt("Close the room before tapping Done.",null); return; }
                if (!scanReview.LoadCapture(sim.AcceptCapture())) { Prompt(scanReview.Error,null); return; }
                scanMessage="";
                Show(Page.Scan);
            },bare:true);
            Label(done,"Done",0,44,15,Accent,true,center:true);
            var guide=Place(layout,"Scan guide",new(.5f,1),new(.5f,1),new(-145,-121),new(145,-59));
            Fill(guide,new Color(0,0,0,.84f),true,round:true);
            var hint=Label(guide,"",0,62,13,Color.white,true,12,center:true);
            bool hasCheck=hint.font.HasCharacter('✓',true,true);
            var mid=new Vector2(1,.5f);
            var slider=Place(layout,"Floor elevation",mid,mid,new(-56,-106),new(-12,106));
            Fill(slider,new Color(1,1,1,.84f),true,true).sprite=floatingPill;
            Fill(Place(slider,"Track",center,center,new(-2,-72),new(2,72)),Muted,round:true);
            var thumb=Place(slider,"Thumb",center,center,new(-14,-14),new(14,14));
            Fill(thumb,Accent,round:true).sprite=floatingPill;
            var drag=slider.gameObject.AddComponent<ElevationDrag>();
            drag.Thumb=thumb; drag.Simulation=sim;
            var up=Top(slider,"Raise",5,22,11);
            Icon(up,Kind.Down,Ink,16);
            up.localRotation=Quaternion.Euler(0,0,180);
            Icon(Top(slider,"Lower",185,22,11),Kind.Down,Ink,16);
            var anchor=new Vector2(.5f,0);
            var dock=Place(layout,"Scanner controls",anchor,anchor,new(-155,13),new(155,79));
            Fill(dock,new Color(1,1,1,.91f),true,true).sprite=floatingPill;
            var back=Tool(Left(dock,"Undo point",4,11,44,44),Kind.Undo,()=>sim.History(true),bare:true);
            var forward=Tool(Left(dock,"Redo point",48,11,44,44),Kind.Redo,()=>sim.History(false),bare:true);
            var place=Left(dock,"Place point",95,7,52,52);
            var add=Control(place,()=>
            {
                int count=sim.Points.Count;
                sim.PlacePoint();
                if (count>0 && sim.Points.Count>count)
                {
                    replay=false;
                    sim.Changed();
                }
            },bare:true);
            var button=Fill(Top(place,"Place fill",1,50,1),Accent,round:true);
            button.sprite=floatingPill;
            Icon(place,Kind.Add,Color.white,32);
            var plus=place.GetComponentInChildren<MeasuredIcon>();
            var angle=Left(dock,"Corner mode",150,9,44,48);
            Control(angle,sim.Toggle,bare:true);
            Icon(Top(angle,"Angle",1,23,10),Kind.Angle,Ink,22);
            var mode=Label(angle,"Free",24,22,12,Ink,true,center:true);
            var adjust=Tool(Left(dock,"Adjust ceiling",194,11,44,44),Kind.Height,sim.EditHeight,bare:true);
            var reset=Left(dock,"Restart scan",238,11,68,44);
            var resetButton=Control(reset,()=>
            {
                if(sim.Editing) sim.CancelEdit();
                else Prompt("Restart this scan?",()=>{ replay=true; sim.Restart(); });
            },bare:true);
            var resetText=Label(reset,"Restart",0,44,13,Ink,true,center:true);
            Control(info,()=>{ replay=true; RefreshScanUI(); },bare:true);
            sim.Changed=RefreshScanUI;
            RefreshScanUI();

            void RefreshScanUI()
            {
                bool first=sim.Points.Count==0;
                slider.gameObject.SetActive(first);
                angle.gameObject.SetActive(sim.Crosshair);
                mode.text=sim.Square?"90°":"Free";
                back.interactable=sim.CanUndo; forward.interactable=sim.CanRedo;
                adjust.gameObject.SetActive(!sim.Editing);
                adjust.interactable=!first && !sim.AimingTop;
                float shift=sim.Crosshair?0:44;
                adjust.GetComponent<RectTransform>().anchoredPosition=new Vector2(216-shift,-33);
                reset.anchoredPosition=new Vector2(272-shift-(sim.Editing?44:0),-33);
                dock.sizeDelta=new Vector2(310-shift-(sim.Editing?44:0),66);
                resetButton.interactable=!first || sim.Offset!=0;
                resetText.text=sim.Editing?"Cancel":"Restart";
                button.color=sim.Snapped?new Color(.92f,.62f,.02f):sim.Ready?Rgb(0x139951):Muted;
                plus.Shape=sim.Snapped||sim.Closed||sim.Editing?Kind.Check:Kind.Add;
                plus.color=sim.Snapped?Ink:Color.white;
                add.interactable=sim.Ready;
                hint.text=sim.Message ?? (first?"Aim at a floor corner. Slide to level the grid, then tap +.":
                    sim.AimingTop?sim.Editing?"Aim up the first line to the ceiling and tap ✓.":"Follow the line up\nto the ceiling and tap +.":
                    replay&&!sim.Closed?"Tap + at each floor corner. Aim at the first line and tap ✓ to close.":"");
                if (!hasCheck) hint.text=hint.text.Replace("✓","the checkmark");
                guide.gameObject.SetActive(hint.text.Length>0);
            }

            void Prompt(string message,Action confirm)
            {
                var shade=Place(layout,"Scan confirmation",Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero);
                Fill(shade,new Color(0,0,0,.25f),true);
                var dialog=Place(shade,"Dialog",center,center,new(-145,-70),new(145,70));
                PanelSurface(dialog);
                Label(dialog,message,6,64,15,Ink,true,12,center:true);
                if(confirm!=null)
                    ActionAt(dialog,"Restart",79,()=>{ Clear(shade);confirm(); },.5f,1,inset:10);
                ActionAt(dialog,confirm==null?"OK":"Cancel",79,()=>Clear(shade),0,confirm==null?1:.5f,inset:10);
            }
        }
    }
}
#endif
