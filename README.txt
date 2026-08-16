DAP Smoke Test - .vscode local extension

想定構成:
Workspace/
  .vscode/
  DapProtocol/
  DapSmokeTest/

既定のDebug Adapter:
DapSmokeTest/bin/Debug/net8.0/DapSmokeTest.exe

実行:
1. DapSmokeTestをビルド
2. 外側のVS Codeで「1. Run DAP Extension Host」をF5
3. 開いたExtension Development Hostで「2. DAP Smoke Test」をF5
4. View > Output > DAP Smoke Test でDAPメッセージを確認

注意:
stdio DAPではstdoutがDAP通信です。
Debug Adapter側でConsole.WriteLine()は使わず、
Console.Error.WriteLine()またはDAP output eventを使用してください。

Node.js/npmインストールは不要です。
