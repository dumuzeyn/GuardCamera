using System;
using System.Collections.Generic;
using System.Linq;

namespace VisionDesk {
    internal static class CameraCatalog {
        internal static string Key(Camera camera){return camera.Serial+":"+camera.Channel;}
        internal static IEnumerable<Camera> WallOrder(IEnumerable<Camera> cameras,Camera anchor) {
            var all=cameras.OrderBy(c=>c.DeviceName,StringComparer.CurrentCultureIgnoreCase).ThenBy(c=>c.Serial,StringComparer.Ordinal).ThenBy(c=>c.Channel).ToList();
            if(anchor==null)return all;
            var same=all.Where(c=>c.Serial==anchor.Serial).OrderBy(c=>c.Channel).ToList();
            return same.Where(c=>c.Channel>=anchor.Channel).Concat(same.Where(c=>c.Channel<anchor.Channel)).Concat(all.Where(c=>c.Serial!=anchor.Serial));
        }
        internal static bool Matches(Camera camera,string query) {
            query=(query??"").Trim();if(query.Length==0)return true;
            return new[]{camera.Name,camera.DeviceName,camera.Serial,camera.Channel.ToString()}.Any(value=>(value??"").IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0);
        }
        internal static IEnumerable<IGrouping<string,Camera>> Groups(IEnumerable<Camera> cameras,string query) {
            return cameras.Where(c=>Matches(c,query)).GroupBy(c=>c.Serial).OrderBy(g=>g.First().DeviceName,StringComparer.CurrentCultureIgnoreCase).ThenBy(g=>g.Key,StringComparer.Ordinal);
        }
    }
}
