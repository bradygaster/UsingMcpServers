// Groups the showcase server's tools by the feature they demonstrate, so the
// Live client can show a catalog per feature. test/live-client.test.mjs checks
// that every tool the real server lists appears here.

export const FEATURES = [
    { id: "tools", label: "Tools and content types", doc: "tools.md", tools: ["get_weather", "list_notes", "save_note", "delete_all_notes", "roll_dice", "divide", "fail_with_protocol_error", "get_image", "get_audio", "get_resource_link", "get_embedded_resource", "echo"] },
    { id: "schemas", label: "Rich JSON Schema inputs", doc: "rich-schemas.md", tools: ["quote_shipment", "route_package"] },
    { id: "progress", label: "Progress and cancellation", doc: "progress-and-cancellation.md", tools: ["long_running_task"] },
    { id: "logging", label: "Logging", doc: "logging.md", tools: ["import_records"] },
    { id: "elicitation", label: "Elicitation (form and URL)", doc: "elicitation.md", tools: ["register_attendee", "connect_account"] },
    { id: "mrtr", label: "Multi round-trip requests", doc: "mrtr.md", tools: ["book_table", "create_workspace"] },
    { id: "sampling", label: "Sampling", doc: "sampling.md", tools: ["summarize_with_client_model", "summarize_with_server_model"] },
    { id: "roots", label: "Roots", doc: "roots.md", tools: ["count_files_in_roots", "count_files_in_directory"] },
    { id: "tasks", label: "Tasks", doc: "tasks.md", tools: ["generate_report", "approve_deployment", "run_failing_job"] },
    { id: "resources", label: "Resources and subscriptions", doc: "resources.md", tools: ["update_note"] },
    { id: "subscriptions", label: "subscriptions/listen", doc: "subscriptions.md", tools: ["subscriptions_publish"] },
    { id: "dynamic-tools", label: "Dynamic tools (list_changed)", doc: "dynamic-tools.md", tools: ["set_beta_tools", "beta_word_count", "beta_reverse_text"] },
    { id: "handles", label: "Handles (carts)", doc: "handles.md", tools: ["cart_create", "cart_add_item", "cart_view"] },
    { id: "filters", label: "Filters and rate limiting", doc: "filters.md", tools: ["whoami", "admin_report"] },
    { id: "headers", label: "HTTP headers", doc: "http-headers.md", tools: ["get_regional_status"] },
    { id: "telemetry", label: "OpenTelemetry", doc: "otel-tracing.md", tools: ["get_trace_context"] },
    { id: "apps", label: "MCP Apps", doc: "apps.md", tools: ["pick_color", "apply_color"] },
];

// The task preference the Live client asks for on 2026-07-28. The server's tool
// listing doesn't carry task support, so it's recorded here. approve_deployment
// fails with -32021 unless the client opts in.
export const TASK_PREFERENCES = {
    generate_report: "prefer",
    approve_deployment: "require",
    run_failing_job: "prefer",
};

const BY_TOOL = new Map(FEATURES.flatMap((f) => f.tools.map((t) => [t, f])));

export function featureOf(toolName) {
    return BY_TOOL.get(toolName) ?? null;
}

/** Groups listed tools by feature; tools missing from FEATURES land in "other". */
export function groupTools(tools) {
    const groups = FEATURES.map((f) => ({ id: f.id, label: f.label, doc: f.doc, tools: [] }));
    const other = { id: "other", label: "Other", doc: null, tools: [] };
    const index = new Map(groups.map((g) => [g.id, g]));
    for (const tool of tools) {
        const feature = featureOf(tool.name);
        (feature ? index.get(feature.id) : other).tools.push(tool);
    }
    return [...groups, other].filter((g) => g.tools.length > 0);
}
