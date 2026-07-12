using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace PDFStudioTests.TestSupport;

/// <summary>
/// Opens PDFs with a fixed password, independently of the app's own <c>PdfDocumentAccess</c> —
/// a test oracle should not lean on the code it's verifying.
///
/// The password-provider delegate must give up after one wrong attempt (<c>Abort = true</c>):
/// PdfSharp re-invokes it for as long as the password keeps being wrong, so a callback that
/// always resupplies the same value loops forever instead of throwing (confirmed empirically —
/// this is exactly the shape of retry logic <c>PdfDocumentAccess.Open</c> itself uses).
/// </summary>
internal static class PdfOpen
{
    public static PdfDocument WithPassword(string path, string password, PdfDocumentOpenMode mode = PdfDocumentOpenMode.Import)
    {
        bool tried = false;
        return PdfReader.Open(path, mode, args =>
        {
            if (!tried) { tried = true; args.Password = password; }
            else args.Abort = true;
        });
    }
}
