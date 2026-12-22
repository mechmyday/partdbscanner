using System.Collections.Generic;

namespace PartDbScanner
{
    /// <summary>
    /// Categories or locations as a tree, made from their full paths ("Room -> Cabinet -> Drawer 3").
    /// The top one stands for no choice.
    /// </summary>
    public sealed class Level
    {
        private const string Arrow = " \u2192 ";

        public string Name = "";
        public Level Parent; // null at the top
        public Choice Choice; // null at the top, and for a level known only from the paths below it
        public readonly List<Level> Children = new List<Level>();

        public string Path
        {
            get { return Parent == null || Parent.Parent == null ? Name : Parent.Path + Arrow + Name; }
        }

        public static Level Tree(List<Choice> choices)
        {
            Level top = new Level();
            foreach (Choice c in choices)
            {
                Level at = top;
                foreach (string name in c.Name.Replace(Arrow, "\n").Split('\n')) at = at.Child(name) ?? at.Add(name);
                if (at.Choice != null) at = at.Parent.Add(at.Name); // the same path twice: keep both
                at.Choice = c;
            }
            return top;
        }

        private Level Child(string name)
        {
            foreach (Level l in Children) if (l.Name == name) return l;
            return null;
        }

        private Level Add(string name)
        {
            Level l = new Level();
            l.Name = name;
            l.Parent = this;
            Children.Add(l);
            return l;
        }

        /// <summary>The level at or below this one with that ID, or null.</summary>
        public Level Find(int id)
        {
            if (Choice != null && Choice.Id == id) return this;
            foreach (Level l in Children)
            {
                Level found = l.Find(id);
                if (found != null) return found;
            }
            return null;
        }
    }
}
