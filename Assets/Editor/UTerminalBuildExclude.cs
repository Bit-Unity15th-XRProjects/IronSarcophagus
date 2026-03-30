// UTerminalBuildExclude — UTerminal.Runtime 어셈블리를 빌드에서 자동 제외
//
// UTerminal은 에디터 전용 툴이지만 Runtime asmdef에 includePlatforms가 비어있어
// Android 빌드 시 System.Text.Json 컴파일 에러가 발생한다.
// 이 스크립트는 빌드 전 asmdef를 Editor 전용으로 패치하고 빌드 후 복원한다.

using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public class UTerminalBuildExclude : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    public int callbackOrder => -100;

    private const string k_asmdefPattern = "com.uterminal.editor*/Runtime/UTerminal.Runtime.asmdef";
    private string _asmdefPath;
    private string _originalContent;

    public void OnPreprocessBuild(BuildReport report)
    {
        string[] files = Directory.GetFiles(
            Path.Combine(Application.dataPath, "../Library/PackageCache"),
            "UTerminal.Runtime.asmdef",
            SearchOption.AllDirectories);

        if (files.Length == 0) return;

        _asmdefPath    = files[0];
        _originalContent = File.ReadAllText(_asmdefPath);

        // includePlatforms 를 Editor 전용으로 교체
        string patched = _originalContent
            .Replace("\"includePlatforms\": []", "\"includePlatforms\": [\"Editor\"]");

        if (patched != _originalContent)
        {
            File.WriteAllText(_asmdefPath, patched);
            Debug.Log("[UTerminalBuildExclude] UTerminal.Runtime asmdef를 Editor 전용으로 패치했습니다.");
        }
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        if (_asmdefPath == null || _originalContent == null) return;

        File.WriteAllText(_asmdefPath, _originalContent);
        Debug.Log("[UTerminalBuildExclude] UTerminal.Runtime asmdef를 원복했습니다.");
    }
}
