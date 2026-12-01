using System.Runtime.InteropServices;
using System.Windows;
using LammeCAD.Application.Clipboard;
using LammeCAD.Domain.Clipboard;

namespace LammeCAD.UI;

/// <summary>Presse-papiers Windows (WPF) : format <see cref="ClipboardCodec.FormatName"/> + texte Unicode joint. Lecture = entrée non fiable.</summary>
public sealed class WpfClipboardPort : IClipboardPort
{
    public bool Write(byte[] fragment, string text)
    {
        try
        {
            var data = new DataObject();
            data.SetData(ClipboardCodec.FormatName, new MemoryStream(fragment, writable: false));
            data.SetText(text ?? "", TextDataFormat.UnicodeText);
            Clipboard.SetDataObject(data, copy: true);
            return true;
        }
        catch (ExternalException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    public byte[]? Read()
    {
        try
        {
            if (!Clipboard.ContainsData(ClipboardCodec.FormatName)) return null;
            switch (Clipboard.GetData(ClipboardCodec.FormatName))
            {
                case MemoryStream ms: return ms.ToArray();   // taille contrôlée par le décodeur
                case byte[] b: return b;
                default: return null;
            }
        }
        catch (ExternalException) { return null; }
        catch (InvalidOperationException) { return null; }
    }
}
