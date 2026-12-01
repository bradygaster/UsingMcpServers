# Feature map

| Feature | Tool | Example arguments |
|---|---|---|
| Tools and structured output | `get_weather` | `{ "city": "Seattle" }` |
| Elicitation | `register_attendee` | `{ "eventName": "MCP Dev Summit" }` |
| Sampling | `summarize_with_client_model` | `{ "text": "MCP lets agents call tools." }` |
| Roots | `count_files_in_roots` | `{}` |
| Progress and cancellation | `long_running_task` | `{ "steps": 5, "stepDelayMs": 500 }` |
| Tasks | `generate_report` | `{ "topic": "MCP adoption", "sections": 2 }` |
| Dynamic tools | `set_beta_tools` | `{ "enabled": true }` |
| MCP Apps | `pick_color` | `{ "initial": "#3366ff" }` |
