const vscode = require('vscode');
const path = require('path');
const fs = require('fs');
const { spawn } = require('child_process');

const LANGUAGE_ID = 'myscript';
const DEBUG_TYPE = 'dap-smoke';
const BUILD_COMMAND = 'dapSmoke.buildScript';

function activate(context) {
    const output = vscode.window.createOutputChannel('DAP Smoke Test');
    const diagnostics = vscode.languages.createDiagnosticCollection(LANGUAGE_ID);
    context.subscriptions.push(output, diagnostics);

    // 既に開いているファイルと、以後開かれるファイルへMyScript Language IDを付与
    // for (const document of vscode.workspace.textDocuments) {
    //     setLanguageIfTarget(document);
    // }

    // context.subscriptions.push(
    //     vscode.workspace.onDidOpenTextDocument(setLanguageIfTarget)
    // );

    // Build
    context.subscriptions.push(
        vscode.commands.registerCommand(BUILD_COMMAND, async () => {
            const target = getCurrentMyScript();
            if (!target) {
                vscode.window.showWarningMessage('MyScriptファイルを開いてください。');
                return;
            }

            await buildScript(target);
        })
    );

    // Debug configuration
    const configurationProvider = {
        provideDebugConfigurations() {
            const target = getCurrentMyScript();
            if (!target) return [];

            return [{
                name: 'DAP Smoke Test',
                type: DEBUG_TYPE,
                request: 'launch',
                program: target,
                stopOnEntry: false
            }];
        },

        resolveDebugConfiguration(folder, config) {
            const target = getCurrentMyScript();
            if (!target) {
                vscode.window.showErrorMessage('MyScriptファイルを開いてください。');
                return undefined;
            }

            config.type ??= DEBUG_TYPE;
            config.request ??= 'launch';
            config.name ??= 'DAP Smoke Test';

            // 常に現在開いているMyScriptをデバッグ対象にする
            config.program = target;
            return config;
        }
    };

    context.subscriptions.push(
        vscode.debug.registerDebugConfigurationProvider(
            DEBUG_TYPE,
            configurationProvider
        ),
        vscode.debug.registerDebugConfigurationProvider(
            DEBUG_TYPE,
            configurationProvider,
            vscode.DebugConfigurationProviderTriggerKind.Dynamic
        )
    );

    // Debug Adapter起動
    const adapterFactory = {
        createDebugAdapterDescriptor(session) {
            const adapterPath = resolveToolPath('adapterPath', session.workspaceFolder);
            if (!fs.existsSync(adapterPath)) {
                const message = `DAP adapter executable was not found: ${adapterPath}`;
                output.appendLine(message);
                vscode.window.showErrorMessage(message);
                throw new Error(message);
            }

            output.appendLine(`Starting adapter: ${adapterPath}`);
            return new vscode.DebugAdapterExecutable(
                adapterPath,
                [],
                { cwd: path.dirname(adapterPath) }
            );
        }
    };

    context.subscriptions.push(
        vscode.debug.registerDebugAdapterDescriptorFactory(DEBUG_TYPE, adapterFactory)
    );

    // DAPトレース
    const trackerFactory = {
        createDebugAdapterTracker(session) {
            return {
                onWillStartSession() {
                    writeTrace(`--- session start: ${session.name} ---`);
                },
                onWillReceiveMessage(message) {
                    writeMessage('VS Code -> Adapter', message);
                },
                onDidSendMessage(message) {
                    writeMessage('Adapter -> VS Code', message);
                },
                onError(error) {
                    writeTrace(`Adapter error: ${error}`);
                },
                onExit(code, signal) {
                    writeTrace(`Adapter exit: code=${String(code)}, signal=${String(signal)}`);
                }
            };
        }
    };

    context.subscriptions.push(
        vscode.debug.registerDebugAdapterTrackerFactory(DEBUG_TYPE, trackerFactory)
    );

    // async function setLanguageIfTarget(document) {
    //     if (document.uri.scheme !== 'file') return;
    //     if (document.languageId === LANGUAGE_ID) return;
    //     if (!isTargetScript(document.uri.fsPath)) return;

    //     await vscode.languages.setTextDocumentLanguage(document, LANGUAGE_ID);
    // }

    // function isTargetScript(filePath) {
    //     const uri = vscode.Uri.file(filePath);
    //     const workspaceFolder = vscode.workspace.getWorkspaceFolder(uri);
    //     if (!workspaceFolder) return false;

    //     const config = vscode.workspace.getConfiguration(LANGUAGE_ID, workspaceFolder.uri);
    //     const scriptRoot = config.get('scriptRoot', 'Scripts');
    //     const scriptExtension = config.get('scriptExtension', '.txt');

    //     const relativePath = path
    //         .relative(workspaceFolder.uri.fsPath, filePath)
    //         .replace(/\\/g, '/');

    //     const root = scriptRoot
    //         .replace(/\\/g, '/')
    //         .replace(/^\/+|\/+$/g, '');

    //     return relativePath.startsWith(`${root}/`)
    //         && relativePath.toLowerCase().endsWith(scriptExtension.toLowerCase());
    // }

    function getCurrentMyScript() {
        const editor = vscode.window.activeTextEditor;
        if (!editor) return undefined;

        const document = editor.document;
        if (document.uri.scheme !== 'file') return undefined;
        if (document.languageId !== LANGUAGE_ID) return undefined;

        return document.uri.fsPath;
    }

    function buildScript(filePath) {
        return new Promise((resolve, reject) => {
            const workspaceFolder = vscode.workspace.getWorkspaceFolder(vscode.Uri.file(filePath));
            const compilerPath = resolveToolPath('compilerPath', workspaceFolder);

            diagnostics.delete(vscode.Uri.file(filePath));
            output.appendLine(`Build: ${filePath}`);

            const process = spawn(compilerPath, [filePath], { windowsHide: true });
            process.stdout.setEncoding('utf8');
            process.stderr.setEncoding('utf8');

            let stdout = '';
            let stderr = '';

            process.stdout.on('data', data => stdout += data);
            process.stderr.on('data', data => stderr += data);

            process.on('close', exitCode => {
                if (stdout) output.append(stdout);
                if (stderr) output.append(stderr);

                // TODO: コンパイラの診断出力形式確定後、stderr/JSONからDiagnosticsを生成する

                if (exitCode === 0) {
                    vscode.window.setStatusBarMessage('$(check) Script Build succeeded', 3000);
                } else {
                    vscode.window.setStatusBarMessage('$(error) Script Build failed', 3000);
                }

                resolve();
            });

            process.on('error', error => {
                output.appendLine(`Compiler start failed: ${error.message}`);
                vscode.window.showErrorMessage(`Compiler start failed: ${error.message}`);
                reject(error);
            });
        });
    }

    function resolveToolPath(settingName, workspaceFolder) {
        const config = vscode.workspace.getConfiguration(
            'dapSmoke',
            workspaceFolder?.uri
        );

        const configuredPath = config.get(settingName);
        if (!configuredPath) {
            throw new Error(`dapSmoke.${settingName} is empty.`);
        }

        if (path.isAbsolute(configuredPath)) {
            return path.normalize(configuredPath);
        }

        const folder = workspaceFolder ?? vscode.workspace.workspaceFolders?.[0];
        if (!folder) {
            throw new Error('A workspace folder is required for a relative tool path.');
        }

        return path.normalize(path.join(folder.uri.fsPath, configuredPath));
    }

    function writeTrace(text) {
        const config = vscode.workspace.getConfiguration('dapSmoke');
        if (config.get('traceMessages')) output.appendLine(text);
    }

    function writeMessage(direction, message) {
        const config = vscode.workspace.getConfiguration('dapSmoke');
        if (!config.get('traceMessages')) return;

        const name = message.command ?? message.event ?? '(unnamed)';
        const seq = message.seq !== undefined ? ` seq=${message.seq}` : '';
        output.appendLine(`${direction}: ${message.type ?? '?'} ${name}${seq}`);
        output.appendLine(JSON.stringify(message, null, 2));
    }
}

function deactivate() {}

module.exports = { activate, deactivate };
