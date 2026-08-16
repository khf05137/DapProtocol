// See https://aka.ms/new-console-template for more information

using System.Text;

Console.OutputEncoding = new UTF8Encoding(false);
Console.SetError(
    new StreamWriter(
        Console.OpenStandardError(),
        new UTF8Encoding(false))
    {
        AutoFlush = true
    });

Console.Error.WriteLine(@"C:\Users\khf05\OneDrive\Documents\vscode\DAP\DapProtocol\Scripts\test.txt(1,1): error MS001: 未定義の変数です。");

return 1;