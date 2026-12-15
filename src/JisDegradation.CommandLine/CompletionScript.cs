using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace JisDegradation.CommandLine;

/// <summary>Arguments 定義から PowerShell / bash / zsh 向け補完スクリプトを生成する（P3）。</summary>
internal static class CompletionScript
{
    public static string Generate(string shell)
    {
        return shell switch
        {
            "powershell" => GeneratePowerShell(),
            "bash" => GenerateBash(),
            "zsh" => GenerateZsh(),
            _ => throw new ArgumentException("不明なシェル: " + shell)
        };
    }

    private static string GeneratePowerShell()
    {
        var sb = new StringBuilder();
        var commands = Arguments.CompletionCommands();
        sb.AppendLine("# JisDegradation PowerShell argument completer");
        sb.AppendLine("$script:__JisDegradationCommands = @(" + string.Join(", ", commands.Select(c => "'" + c + "'")) + ")");
        sb.AppendLine("$script:__JisDegradationOptions = @{");
        foreach (var cmd in commands)
        {
            var opts = Arguments.CompletionOptions(cmd);
            sb.AppendLine("    '" + cmd + "' = @(" + string.Join(", ", opts.Select(o => "'" + o + "'")) + ")");
        }
        sb.AppendLine("}");
        sb.AppendLine("Register-ArgumentCompleter -Native -CommandName @('JisDegradation.Cli', 'JisDegradation.Cli.exe', 'JisDegradation', 'JisDegradation.exe') -ScriptBlock {");
        sb.AppendLine("    param($wordToComplete, $commandAst, $cursorPosition)");
        sb.AppendLine("    $tokens = @($commandAst.CommandElements | ForEach-Object { $_.Extent.Text })");
        sb.AppendLine("    if ($tokens.Count -le 1 -or ($tokens.Count -eq 2 -and $wordToComplete -ne '' -and $tokens[1] -eq $wordToComplete)) {");
        sb.AppendLine("        $script:__JisDegradationCommands | Where-Object { $_ -like \"$wordToComplete*\" } | ForEach-Object {");
        sb.AppendLine("            [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_)");
        sb.AppendLine("        }");
        sb.AppendLine("        return");
        sb.AppendLine("    }");
        sb.AppendLine("    $sub = $tokens[1]");
        sb.AppendLine("    if ($sub -eq 'profile' -and ($tokens.Count -eq 2 -or ($tokens.Count -eq 3 -and $wordToComplete -ne ''))) {");
        sb.AppendLine("        @('init', 'validate', 'show') | Where-Object { $_ -like \"$wordToComplete*\" } | ForEach-Object {");
        sb.AppendLine("            [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_)");
        sb.AppendLine("        }");
        sb.AppendLine("        return");
        sb.AppendLine("    }");
        sb.AppendLine("    if ($sub -eq 'completion' -and ($tokens.Count -eq 2 -or ($tokens.Count -eq 3 -and $wordToComplete -ne ''))) {");
        sb.AppendLine("        @('powershell', 'bash', 'zsh') | Where-Object { $_ -like \"$wordToComplete*\" } | ForEach-Object {");
        sb.AppendLine("            [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_)");
        sb.AppendLine("        }");
        sb.AppendLine("        return");
        sb.AppendLine("    }");
        sb.AppendLine("    $list = $script:__JisDegradationOptions[$sub]");
        sb.AppendLine("    if ($null -ne $list) {");
        sb.AppendLine("        $list | Where-Object { $_ -like \"$wordToComplete*\" } | ForEach-Object {");
        sb.AppendLine("            [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterName', $_)");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string GenerateBash()
    {
        var sb = new StringBuilder();
        var commands = Arguments.CompletionCommands();
        sb.AppendLine("# JisDegradation bash completion");
        sb.AppendLine("_jis_degradation_completions() {");
        sb.AppendLine("    local cur prev cmd");
        sb.AppendLine("    cur=\"${COMP_WORDS[COMP_CWORD]}\"");
        sb.AppendLine("    if [[ $COMP_CWORD -eq 1 ]]; then");
        sb.AppendLine("        COMPREPLY=( $(compgen -W \"" + string.Join(" ", commands) + "\" -- \"$cur\") )");
        sb.AppendLine("        return 0");
        sb.AppendLine("    fi");
        sb.AppendLine("    cmd=\"${COMP_WORDS[1]}\"");
        sb.AppendLine("    if [[ \"$cmd\" == \"profile\" && $COMP_CWORD -eq 2 ]]; then");
        sb.AppendLine("        COMPREPLY=( $(compgen -W \"init validate show\" -- \"$cur\") )");
        sb.AppendLine("        return 0");
        sb.AppendLine("    fi");
        sb.AppendLine("    if [[ \"$cmd\" == \"completion\" && $COMP_CWORD -eq 2 ]]; then");
        sb.AppendLine("        COMPREPLY=( $(compgen -W \"powershell bash zsh\" -- \"$cur\") )");
        sb.AppendLine("        return 0");
        sb.AppendLine("    fi");
        sb.AppendLine("    case \"$cmd\" in");
        foreach (var cmd in commands)
        {
            var opts = Arguments.CompletionOptions(cmd);
            sb.AppendLine("        " + cmd + ") COMPREPLY=( $(compgen -W \"" + string.Join(" ", opts) + "\" -- \"$cur\") ) ;;");
        }
        sb.AppendLine("    esac");
        sb.AppendLine("    return 0");
        sb.AppendLine("}");
        sb.AppendLine("complete -F _jis_degradation_completions JisDegradation.Cli JisDegradation.Cli.exe JisDegradation JisDegradation.exe");
        return sb.ToString();
    }

    private static string GenerateZsh()
    {
        var sb = new StringBuilder();
        var commands = Arguments.CompletionCommands();
        sb.AppendLine("#compdef JisDegradation.Cli JisDegradation.Cli.exe JisDegradation JisDegradation.exe");
        sb.AppendLine("_jis_degradation() {");
        sb.AppendLine("    local -a commands");
        sb.AppendLine("    commands=(");
        foreach (var cmd in commands)
            sb.AppendLine("        '" + cmd + ":" + cmd + "'");
        sb.AppendLine("    )");
        sb.AppendLine("    if (( CURRENT == 2 )); then");
        sb.AppendLine("        _describe 'command' commands");
        sb.AppendLine("        return");
        sb.AppendLine("    fi");
        sb.AppendLine("    case \"$words[2]\" in");
        foreach (var cmd in commands)
        {
            var opts = Arguments.CompletionOptions(cmd);
            if (cmd == "profile")
            {
                sb.AppendLine("        profile)");
                sb.AppendLine("            if (( CURRENT == 3 )); then _values 'subcommand' init validate show; else _values 'option' " + string.Join(" ", opts) + "; fi ;;");
            }
            else if (cmd == "completion")
            {
                sb.AppendLine("        completion)");
                sb.AppendLine("            if (( CURRENT == 3 )); then _values 'shell' powershell bash zsh; else _values 'option' " + string.Join(" ", opts) + "; fi ;;");
            }
            else
            {
                sb.AppendLine("        " + cmd + ") _values 'option' " + string.Join(" ", opts) + " ;;");
            }
        }
        sb.AppendLine("    esac");
        sb.AppendLine("}");
        sb.AppendLine("_jis_degradation \"$@\"");
        return sb.ToString();
    }
}
