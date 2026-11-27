using System;
using System.Drawing;

namespace VisionDesk {
    internal static class VideoLayout {
        internal static Rectangle CoverBounds(Size viewport,Size source) {
            if(viewport.Width<1||viewport.Height<1)return Rectangle.Empty;if(source.Width<1||source.Height<1)source=new Size(16,9);
            double scale=Math.Max((double)viewport.Width/source.Width,(double)viewport.Height/source.Height);
            int width=Math.Max(viewport.Width,(int)Math.Ceiling(source.Width*scale)),height=Math.Max(viewport.Height,(int)Math.Ceiling(source.Height*scale));
            return new Rectangle((viewport.Width-width)/2,(viewport.Height-height)/2,width,height);
        }
        internal static Rectangle[] WallBounds(Size area,Size grid,Size[] sources,int header,Size padding,int gap) {
            var result=new Rectangle[sources.Length];if(grid.Width<1||grid.Height<1||sources.Length==0)return result;
            var ratios=new double[grid.Width];for(int i=0;i<sources.Length;i++){Size source=sources[i];double ratio=source.Width>0&&source.Height>0?(double)source.Width/source.Height:16d/9;ratios[i%grid.Width]=Math.Max(ratios[i%grid.Width],ratio);}
            double sum=0;foreach(double ratio in ratios)sum+=ratio;
            int frameHeight=(int)Math.Floor(Math.Min((double)area.Height/grid.Height-header-padding.Height-gap,(area.Width-grid.Width*(padding.Width+gap))/sum));
            if(frameHeight<1)return result;
            var widths=new int[grid.Width];int totalWidth=0;for(int i=0;i<widths.Length;i++){widths[i]=(int)Math.Floor(frameHeight*ratios[i])+padding.Width+gap;totalWidth+=widths[i];}
            int rowHeight=frameHeight+header+padding.Height+gap,y=Math.Max(0,(area.Height-rowHeight*grid.Height)/2);
            for(int row=0;row<grid.Height;row++){int x=Math.Max(0,(area.Width-totalWidth)/2);for(int col=0;col<grid.Width;col++){int i=row*grid.Width+col;if(i>=sources.Length)break;result[i]=TileBounds(new Rectangle(x,y+row*rowHeight,widths[col],rowHeight),sources[i],header,padding,gap);x+=widths[col];}}
            return result;
        }
        internal static Rectangle TileBounds(Rectangle slot,Size source,int header,Size padding,int gap) {
            int width=slot.Width-padding.Width-gap,height=slot.Height-header-padding.Height-gap;
            if(width<1||height<1)return Rectangle.Empty;
            Size frame=Bounds(new Size(width,height),source,false).Size;
            Size outer=new Size(frame.Width+padding.Width,frame.Height+header+padding.Height);
            return new Rectangle(slot.X+(slot.Width-outer.Width)/2,slot.Y+(slot.Height-outer.Height)/2,outer.Width,outer.Height);
        }
        internal static Rectangle Bounds(Size viewport,Size source,bool original) {
            if(viewport.Width<1||viewport.Height<1)return Rectangle.Empty;
            if(source.Width<1||source.Height<1)source=new Size(16,9);
            double fit=Math.Min((double)viewport.Width/source.Width,(double)viewport.Height/source.Height);
            double scale=original?Math.Min(1,fit):fit;
            int width=Math.Max(1,(int)Math.Round(source.Width*scale)),height=Math.Max(1,(int)Math.Round(source.Height*scale));
            return new Rectangle(Math.Max(0,(viewport.Width-width)/2),Math.Max(0,(viewport.Height-height)/2),width,height);
        }
        internal static Rectangle WindowBounds(Rectangle current,Size viewport,Size source,Size minimum,Rectangle workArea) {
            if(source.Width<1||source.Height<1||workArea.Width<1||workArea.Height<1)return current;
            int width=Math.Min(workArea.Width,Math.Max(minimum.Width,current.Width-viewport.Width+source.Width));
            int height=Math.Min(workArea.Height,Math.Max(minimum.Height,current.Height-viewport.Height+source.Height));
            int x=Math.Max(workArea.Left,Math.Min(current.Left,workArea.Right-width));
            int y=Math.Max(workArea.Top,Math.Min(current.Top,workArea.Bottom-height));
            return new Rectangle(x,y,width,height);
        }
    }
}
