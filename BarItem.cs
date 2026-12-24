using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Media;

namespace LiteBar
{
    public class BarItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        void Raise(string name)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }

        string title = "";
        bool active, running;
        ImageSource icon;

        public string Key = "";
        public string FilePath;          // mida käivitada
        public string ExePath;           // mille järgi töötavaid aknaid tuvastada
        public bool Pinned;
        public List<System.IntPtr> Hwnds = new List<System.IntPtr>();

        public string Title { get { return title; } set { if (title != value) { title = value; Raise("Title"); } } }
        public ImageSource Icon { get { return icon; } set { if (icon != value) { icon = value; Raise("Icon"); } } }
        public bool IsActive { get { return active; } set { if (active != value) { active = value; Raise("IsActive"); } } }
        public bool IsRunning { get { return running; } set { if (running != value) { running = value; Raise("IsRunning"); } } }
    }
}
