import { readFileSync, readdirSync, statSync } from "node:fs";
import { extname, join, relative } from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = fileURLToPath(new URL(".", import.meta.url));
const statesDir = join(__dirname, "..", "code-states");

const STATE_META = [
  {
    id: "state-1",
    label: "1 - Core server (VS Code host)",
    description: "server.js with add + greet tools, connected via VS Code",
    chapter: "1",
  },
  {
    id: "state-2",
    label: "1 - Cost estimator challenge",
    description: "Adds estimate_cost tool, connected via VS Code",
    chapter: "1",
  },
  {
    id: "state-3",
    label: "2 - Weather tool",
    description: "Adds get_weather via Open-Meteo API, connected via VS Code",
    chapter: "2",
  },
  {
    id: "state-4",
    label: "3 - Autodesk APS (2-legged)",
    description:
      "server.js (weather) + standalone aps-server (OSS: list + create buckets), both in mcp.json",
    chapter: "3",
  },
  {
    id: "state-5",
    label: "4 - User Authentication with APS (3-legged)",
    description:
      "aps-server with OSS tools + 3-legged OAuth routes + get_user_info, connected directly via mcp.json",
    chapter: "4",
  },
  {
    id: "state-6",
    label: "5 - Advanced (client.js + agent.js)",
    description: "client.js calling all workshop tools + Gemini agent.js",
    chapter: "5",
  },
  {
    id: "state-7",
    label: "5 - Challenges (system prompt + REPL)",
    description:
      "agent.js with system prompt for AEC professionals and interactive REPL loop",
    chapter: "5",
  },
  {
    id: "state-1-dotnet",
    label: "1 - Core server (.NET)",
    description:
      "C# ASP.NET Core MCP server with add + greet tools, connected via VS Code",
    chapter: "1",
  },
  {
    id: "state-2-dotnet",
    label: "1 - Cost estimator challenge (.NET)",
    description:
      "C# ASP.NET Core MCP server adding the estimate_cost tool, connected via VS Code",
    chapter: "1",
  },
  {
    id: "state-3-dotnet",
    label: "2 - Weather tool (.NET)",
    description:
      "C# ASP.NET Core MCP server adding get_weather tool via Open-Meteo HTTP APIs, connected via VS Code",
    chapter: "2",
  },
  {
    id: "state-4-dotnet",
    label: "3 - Autodesk APS (2-legged) (.NET)",
    description:
      "C# ASP.NET Core MCP Server.cs (weather) + APS server with list_buckets + create_bucket, connected via VS Code",
    chapter: "3",
  },
  {
    id: "state-5-dotnet",
    label: "4 - User Authentication with APS (3-legged) (.NET)",
    description:
      "C# ASP.NET Core APS MCP server with list_buckets, create_bucket, get_user_info + 3-legged OAuth routes",
    chapter: "4",
  },
  {
    id: "state-6-dotnet",
    label: "5 - Advanced (Client.cs + Agent.cs) (.NET)",
    description: "C# MCP client calling all workshop tools + Gemini-powered Agent.cs",
    chapter: "5",
  },
  {
    id: "state-7-dotnet",
    label: "5 - Challenges (system prompt + REPL) (.NET)",
    description:
      "C# Agent.cs with system prompt for AEC professionals and interactive REPL loop",
    chapter: "5",
  },
  {
    id: "state-1-python",
    label: "1 - Core server (Python)",
    description:
      "Python MCP server with add + greet tools, connected via VS Code",
    chapter: "1",
  },
  {
    id: "state-2-python",
    label: "1 - Cost estimator challenge (Python)",
    description:
      "Python MCP server adding the estimate_cost tool, connected via VS Code",
    chapter: "1",
  },
  {
    id: "state-3-python",
    label: "2 - Weather tool (Python)",
    description:
      "Python MCP server adding get_weather tool via Open-Meteo HTTP APIs, connected via VS Code",
    chapter: "2",
  },
  {
    id: "state-4-python",
    label: "3 - Autodesk APS (2-legged) (Python)",
    description:
      "Python MCP server (weather) + standalone aps-server (OSS: list + create buckets), both in mcp.json",
    chapter: "3",
  },
  {
    id: "state-5-python",
    label: "4 - User Authentication with APS (3-legged) (Python)",
    description:
      "Python APS MCP server with list_buckets, create_bucket, get_user_info + 3-legged OAuth routes",
    chapter: "4",
  },
  {
    id: "state-6-python",
    label: "5 - Advanced (client.py + agent.py) (Python)",
    description:
      "Python MCP client calling all workshop tools + Gemini-powered agent.py",
    chapter: "5",
  },
  {
    id: "state-7-python",
    label: "5 - Challenges (system prompt + REPL) (Python)",
    description:
      "Python agent.py with system prompt for AEC professionals and interactive REPL loop",
    chapter: "5",
  }
];

const LANG_MAP = {
  ".js": "javascript",
  ".json": "json",
  ".md": "markdown",
  ".env": "bash",
  ".cs": "csharp",
  ".csproj": "xml",
  ".py": "python",
};

// Build artifacts and OS noise we never want to show on the Source Code page.
const IGNORE_NAMES = new Set([
  "node_modules",
  "bin",
  "obj",
  ".DS_Store",
  ".vscode",
  ".venv",
  "__pycache__",
  ".mypy_cache",
  ".pytest_cache",
  ".ruff_cache",
]);

function walkDir(dir, baseDir) {
  const files = [];
  for (const entry of readdirSync(dir)) {
    if (IGNORE_NAMES.has(entry)) continue;
    const full = join(dir, entry);
    const rel = relative(baseDir, full).replace(/\\/g, "/");
    const st = statSync(full);
    if (st.isDirectory()) {
      files.push(...walkDir(full, baseDir));
    } else {
      files.push({ fullPath: full, relativePath: rel });
    }
  }
  return files;
}

// File sort order: show root files before .vscode/
function sortFiles(files) {
  return [...files].sort((a, b) => {
    const aDepth = a.relativePath.split("/").length;
    const bDepth = b.relativePath.split("/").length;
    if (aDepth !== bDepth) return aDepth - bDepth;
    return a.relativePath.localeCompare(b.relativePath);
  });
}

export default {
  async load() {
    const { createHighlighter } = await import("shiki");

    const highlighter = await createHighlighter({
      themes: ["github-light", "github-dark"],
      langs: ["javascript", "json", "bash", "markdown", "csharp", "xml", "python"],
    });

    const states = STATE_META.map((meta) => {
      const stateDir = join(statesDir, meta.id);
      const rawFiles = walkDir(stateDir, stateDir);
      const sortedFiles = sortFiles(rawFiles);

      const files = sortedFiles.map(({ fullPath, relativePath }) => {
        const content = readFileSync(fullPath, "utf-8");
        const ext = extname(fullPath);
        const language = LANG_MAP[ext] ?? "text";

        const highlightedHtml = highlighter.codeToHtml(content, {
          lang: language,
          themes: { light: "github-light", dark: "github-dark" },
        });

        return { path: relativePath, content, highlightedHtml, language };
      });

      return { ...meta, files };
    });

    return { states };
  },
};
