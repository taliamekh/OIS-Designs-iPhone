using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        bool openingAdvanced;
        OpeningPlacementGuides openingDistances;
        FloorPlan paletteAnchorFloor;
        PlanWall paletteAnchorWall;
        WallFace paletteAnchorFace;
        double paletteAnchorAlong;
        internal bool OpeningAdvancedDimensionsOpen => openingAdvanced;

        void MakeOpeningGuides()
        {
            var clip = Place(layout, "Opening placement guides", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            clip.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
            var ink = Place(clip, "Opening guide ink", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            openingDistances = ink.gameObject.AddComponent<OpeningPlacementGuides>();
            openingDistances.Configure(font);
        }

        void UpdateOpeningGuides()
        {
            if (!openingDistances) return;
            var host = (RectTransform)openingDistances.transform.parent;
            bool visible = OpeningEditorActive && openingWall != null && openingProposal != null &&
                openingProposal.CheckData() == null && !NumericKeypadOpen;
            host.gameObject.SetActive(visible);
            if (!visible) return;
            PlaceOnStage(host);
            openingDistances.Show(preview.Camera, CurrentCut(), project.LevelOffset, unit,
                openingError == null ? Accent : Rgb(0x9d3739), preview.View == RoomView.Plan);
        }

        void ToggleOpeningAdvancedDimensions()
        {
            openingAdvanced = !openingAdvanced;
            Show(Page.OpeningPlacement);
        }

        void ChooseOpeningPalettePreset(OpeningPaletteChoice choice)
        {
            if (choice == null || !project.Editable || project.Draft != null) return;
            windowsOnly = choice.Kind == OpeningKind.Window;
            ChooseOpening(choice.Kind,false);
            openingSize = new OpeningSize(choice.DefaultWidth,choice.DefaultHeight,choice.DefaultSill);
            openingVisualStyleId = choice.StyleId;
            openingAdvanced = editOpening = repeatOpening = false;
            ClearOpeningTarget();
            openingNotice = "";
            project.ClearStatus();
            PrimeOpeningOnVisibleWall();
            paletteAnchorFloor = null; paletteAnchorWall = null;
            Show(Page.OpeningPlacement);
        }

        void PrimeOpeningOnVisibleWall()
        {
            double along = 0;
            if (paletteAnchorFloor == project.Floor && paletteAnchorWall != null)
            {
                openingWall = paletteAnchorWall; openingFace = paletteAnchorFace; along = paletteAnchorAlong;
            }
            else
            {
                foreach (var y in new[] {.72f,.9f,.5f})
                {
                    foreach (var x in new[] {.5f,.25f,.75f})
                    {
                        var point = new Vector2(Mathf.Lerp(stage.xMin,stage.xMax,x),Mathf.Lerp(stage.yMin,stage.yMax,y));
                        if (!WallFacePicking.TryPick(project,preview,point,out var hit,includeOpenings:true)) continue;
                        openingWall=hit.Wall; openingFace=hit.Face;
                        along=PlanGeometry.Along(new PlanPoint(hit.Point.x,hit.Point.z),openingWall.A,openingWall.Axis);
                        break;
                    }
                    if (openingWall != null) break;
                }
                if (openingWall == null)
                {
                    openingWall = project.Walls.FirstOrDefault(wall=>!wall.Removed && wall.Faces.Any(face=>face.Room.Id==project.ActiveRoom.Id) &&
                        (preview.View==RoomView.Plan || project.SurfaceWallVisible(wall)));
                    if (openingWall == null) return;
                    openingFace=openingWall.Faces.First(face=>face.Room.Id==project.ActiveRoom.Id);
                    var mid=WallOpening.Span(openingWall,openingFace); along=(mid.low+mid.high)*.5;
                }
            }
            var span=WallOpening.Span(openingWall,openingFace);
            double width=span.high-span.low;
            double clear=WallOpening.FrameExtent+WallOpening.EndClearance;
            double maximumWidth=Math.Max(.3,width-2*clear);
            if (openingKind is OpeningKind.SurfaceSliding or OpeningKind.PocketSliding) maximumWidth=Math.Max(.3,maximumWidth/2);
            double ceiling=openingWall.Faces.Min(face=>face.Room.Interior.Height)-WallOpening.FrameTop;
            double height=Math.Min(openingSize.Height,Math.Max(.3,ceiling));
            openingSize=new OpeningSize(Math.Min(openingSize.Width,maximumWidth),height,
                windowsOnly ? Math.Clamp(openingSize.Sill,0,Math.Max(0,ceiling-height)) : 0);
            double desired=(openingFace.Forward ? along-span.low : span.high-along)-openingSize.Width/2;
            double high=Math.Max(clear,width-openingSize.Width-clear);
            openingOffset=Math.Clamp(desired,clear,high);
            var offsets=new List<double> {openingOffset,clear,high};
            for (int i=1;i<32;i++) offsets.Add(clear+(high-clear)*i/32);
            foreach (double offset in offsets.Distinct().OrderBy(value=>Math.Abs(value-openingOffset)))
                if (OpeningPoseValid(offset,openingSize.Sill)) {openingOffset=offset;break;}
        }

        bool OpeningPoseValid(double offset,double sill)
        {
            if (openingWall == null || openingFace.Room == null) return false;
            var proposal=PlanOpening.OnWall(openingId,openingWall,openingFace,openingKind,offset,
                openingSize.Width,openingSize.Height,sill,atStart,intoRoom,openingCasing,openingVisualStyleId);
            return proposal.CheckData()==null && project.Floor.WithOpening(proposal).Validate()==null;
        }

        void MoveOpeningLocally(double offset,double sill)
        {
            var span=WallOpening.Span(openingWall,openingFace);
            double clear=WallOpening.FrameExtent+WallOpening.EndClearance;
            double maximum=Math.Max(clear,span.high-span.low-openingSize.Width-clear);
            offset=Math.Clamp(offset,clear,maximum);
            sill=windowsOnly ? Math.Clamp(sill,0,Math.Max(0,openingWall.Faces.Min(face=>face.Room.Interior.Height)-
                openingSize.Height-WallOpening.FrameTop)) : 0;
            double beforeOffset=openingOffset,beforeSill=openingSize.Sill;
            if (openingError != null)
            { openingOffset=offset; openingSize=new OpeningSize(openingSize.Width,openingSize.Height,sill); return; }
            double amount=0;
            int steps=Math.Clamp((int)Math.Ceiling(Math.Max(Math.Abs(offset-beforeOffset),Math.Abs(sill-beforeSill))/.02),1,256);
            for (int step=1;step<=steps;step++)
            {
                double next=(double)step/steps;
                if (Valid(next)) {amount=next;continue;}
                double low=amount,high=next;
                for (int i=0;i<24;i++) {double mid=(low+high)*.5;if(Valid(mid))low=mid;else high=mid;}
                amount=low; break;
            }
            openingOffset=beforeOffset+(offset-beforeOffset)*amount;
            openingSize=new OpeningSize(openingSize.Width,openingSize.Height,beforeSill+(sill-beforeSill)*amount);
            bool Valid(double t) => OpeningPoseValid(beforeOffset+(offset-beforeOffset)*t,beforeSill+(sill-beforeSill)*t);
        }
    }
}
