using System.Windows;
using System.Windows.Media;

namespace SandVisor.Desktop;

public sealed class Trace : FrameworkElement {
    public Brush Line {get;set;}=Brushes.Teal;
    private double[] values=[];
    private double floor;
    public void Set(IEnumerable<double> input,double minimum){
        values=input.Select(x=>Math.Max(x,0)).ToArray();floor=minimum;
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc){
        double w=ActualWidth,h=ActualHeight-2;
        if(w<4||h<3)return;
        var rule=new Pen(new SolidColorBrush(Color.FromRgb(230,235,242)),1);
        foreach(double y in new[]{2.0,h/2,h})dc.DrawLine(rule,new Point(0,y),new Point(w,y));
        if(values.Length<1)return;
        double range=Math.Max(floor,values.Max()*1.05);
        Point At(int i)=>new(values.Length==1?w-2:i*(w-2)/(values.Length-1)+1,h-values[i]*(h-3)/range);
        var mesh=new StreamGeometry();
        using(var c=mesh.Open()){
            c.BeginFigure(new Point(1,h),true,true);
            for(int i=0;i<values.Length;i++)c.LineTo(At(i),true,false);
            c.LineTo(new Point(w-1,h),true,false);
        }
        if(Line is SolidColorBrush line){
            var top=line.Color;top.A=54;
            var bottom=top;bottom.A=3;
            dc.DrawGeometry(new LinearGradientBrush(top,bottom,90),null,mesh);
        }
        var ink=new Pen(Line,1.8){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        for(int i=1;i<values.Length;i++)dc.DrawLine(ink,At(i-1),At(i));
        dc.DrawEllipse(Line,null,At(values.Length-1),2.3,2.3);
    }
}
