// PreToolUse hook: blocks reads/edits of .env files and *.tfvars, and shell
// commands that mention them. .env.example and *.tfvars.example are allowed.
// Exit code 2 blocks the tool call and shows the message to Claude.
let raw = "";
process.stdin.on("data", (c) => (raw += c));
process.stdin.on("end", () => {
  let input;
  try {
    input = JSON.parse(raw);
  } catch {
    process.exit(0);
  }
  const ti = input.tool_input ?? {};
  const target = String(ti.file_path ?? ti.path ?? ti.command ?? "");
  const sensitive =
    /(^|[\s"'\\/=])\.env(\.(?!example\b)[\w.-]+)?(?=$|[\s"'\\/;|&])/i.test(target) ||
    /\.tfvars(?!\.example)\b/i.test(target);
  if (sensitive) {
    console.error(
      "Blocked: this touches .env or *.tfvars, which hold local secrets. " +
        "Use .env.example for documentation and ask the user to change real values."
    );
    process.exit(2);
  }
  process.exit(0);
});
