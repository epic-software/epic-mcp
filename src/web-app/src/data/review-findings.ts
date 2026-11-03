import type {
  CodeExcerptViewModel,
  ConcernContentRevisionViewModel,
  ReviewWorkspaceViewModel,
  SeverityTone,
} from "@/viewmodels/findings"

const owner = {
  repositoryKey: "sample-commerce",
  repositoryName: "commerce-api",
  branch: "feature/order-processing",
  commit: "4f8a2c1",
  pullRequestNumber: 248,
  pullRequestUrl: null,
}
const createdAt = "2026-10-30T09:00:00Z"
const paymentExcerpt: CodeExcerptViewModel = {
  path: "src/Orders/SubmitOrderHandler.cs",
  language: "csharp",
  firstLine: 42,
  lines: [
    "public async Task<Order> SubmitAsync(OrderRequest request)",
    "{",
    "    var order = await repository.FindAsync(request.OrderId);",
    "",
    "    await paymentGateway.ChargeAsync(order.Total);",
    "    order.MarkAsSubmitted();",
    "",
    "    await repository.SaveAsync(order);",
    "    return order;",
    "}",
  ],
  highlightedLines: [46, 47],
}

const descriptions = [
  {
    id: "001",
    title: "Concurrent submissions can charge the same order twice",
    description:
      "The payment operation runs before the order state is saved. Two overlapping submissions can both charge the same order.",
    severity: "Critical",
    tone: "critical",
    category: "Concurrency",
    path: paymentExcerpt.path,
    firstLine: 42,
    summary:
      "The submission handler charges the payment method before it saves the submitted state. Two requests can both read the same pending order and enter the payment operation. Each request can produce a successful charge. Saving the final order state does not reverse the second payment.",
    likelihood:
      "Reachable when two submissions for the same order overlap. Request retries and repeated clicks can create this condition.",
    comment:
      "The payment call runs before the submitted state is saved. Two overlapping requests can both charge the same order. Could we claim the submission atomically and pass an idempotency key to the payment adapter?",
  },
  {
    id: "002",
    title: "A failed order save leaves inventory reserved",
    description:
      "The failure path returns without releasing the reservation, so a retry can retain inventory from the previous attempt.",
    severity: "High",
    tone: "high",
    category: "Reliability",
    path: "src/Inventory/ReserveInventory.cs",
    firstLine: 76,
    summary:
      "Inventory is reserved before the order is saved. If persistence fails, the reservation remains active. A later retry can create a second reservation while the first still consumes stock.",
    likelihood:
      "Reachable when persistence fails after a successful reservation.",
    comment:
      "Could we release the inventory reservation when saving the order fails, or make the reservation idempotent across retries?",
  },
  {
    id: "003",
    title: "Retry policy ignores the cancellation token",
    description:
      "The retry delay continues after the caller cancels the request, retaining a worker until the delay finishes.",
    severity: "High",
    tone: "high",
    category: "Cancellation",
    path: "src/Payments/PaymentRetryPolicy.cs",
    firstLine: 28,
    summary:
      "The delay between payment attempts does not observe caller cancellation. Cancelled requests can continue holding resources and attempt another payment.",
    likelihood: "Reachable when a request is cancelled during the retry delay.",
    comment:
      "Could we pass the caller's cancellation token to the delay and check cancellation before the next attempt?",
  },
  {
    id: "004",
    title: "The list query has no stable secondary sort",
    description:
      "Orders with identical creation timestamps can change position between requests, producing inconsistent pages.",
    severity: "Medium",
    tone: "medium",
    category: "Data access",
    path: "src/Orders/OrderQueries.cs",
    firstLine: 18,
    summary:
      "Sorting by creation time alone leaves ties unordered. Pagination can show an order twice or omit it when tied rows change position.",
    likelihood: "Reachable when multiple orders share a creation timestamp.",
    comment:
      "Could we add the order ID as a secondary sort so pagination has a deterministic order?",
  },
  {
    id: "005",
    title: "The validation response omits the field name",
    description:
      "The response returns a generic validation message, so clients cannot associate the error with a specific input.",
    severity: "Low",
    tone: "low",
    category: "API design",
    path: "src/Api/ValidationResponse.cs",
    firstLine: 12,
    summary:
      "Validation responses contain a message without a field identifier. Clients cannot place the error beside the affected input.",
    likelihood: "Reachable whenever field validation fails.",
    comment:
      "Could we include the field name alongside each validation message?",
  },
  {
    id: "006",
    title: "Authorization policy is absent from the export endpoint",
    description:
      "The endpoint's required authorization policy needs review before the concern can be accepted.",
    severity: "High",
    tone: "high",
    category: "Security",
    path: "src/Api/ExportEndpoint.cs",
    firstLine: 21,
    summary:
      "The sample endpoint does not show a policy check. Global middleware and endpoint conventions have not been assessed.",
    likelihood: null,
    comment: "",
  },
  {
    id: "007",
    title: "Order totals may lose precision during conversion",
    description:
      "The conversion path needs evidence about the currency scale before a review decision.",
    severity: "Medium",
    tone: "medium",
    category: "Data integrity",
    path: "src/Orders/OrderTotal.cs",
    firstLine: 34,
    summary:
      "The sample conversion may round values before persistence. The business rounding rule is not supplied.",
    likelihood: null,
    comment: "",
  },
  {
    id: "008",
    title: "The health check records an unnecessary payload",
    description:
      "A previous sample concern retained in the archive for reference.",
    severity: "Low",
    tone: "low",
    category: "Observability",
    path: "src/Api/HealthCheck.cs",
    firstLine: 9,
    summary:
      "The health check sample logs its response payload on every request.",
    likelihood: null,
    comment:
      "Could we keep the health check log focused on status and duration?",
  },
] as const

const contentRevisions: ConcernContentRevisionViewModel[] = descriptions.map(
  (item) => ({
    id: `REV-${item.id}-1`,
    repositoryKey: owner.repositoryKey,
    title: item.title,
    shortDescription: item.description,
    severity: { label: item.severity, tone: item.tone as SeverityTone },
    reporter:
      item.id === "002"
        ? { name: "Alex Morgan", role: "Engineer" }
        : { name: "Code reviewer", role: "Review agent" },
    claimAssessment: {
      executiveSummary: item.summary,
      likelihood: item.likelihood,
    },
    codeExcerpts: item.id === "001" ? [paymentExcerpt] : null,
    chainOfEvents:
      item.id === "001"
        ? [
            {
              title: "Two requests read the pending order",
              description:
                "Neither request has saved a state transition when the second request reads the order.",
              excerptIndex: 0,
            },
            {
              title: "Both requests call the payment adapter",
              description:
                "The payment side effect runs before the submitted state is persisted.",
              excerptIndex: 0,
            },
            {
              title: "The final save cannot undo a payment",
              description:
                "Both payment operations may succeed even though the stored order shows one submission.",
              excerptIndex: null,
            },
          ]
        : null,
    reproductionReport:
      item.id === "001"
        ? {
            preconditions:
              "Use a test payment adapter and an order that has not been submitted.",
            instructions: [
              "Create an order with a valid payment method.",
              "Submit two requests for the same order before the first request completes.",
              "Inspect the payment adapter calls and the final order state.",
            ],
            expectedResult: "One submission produces one payment operation.",
            actualResult: null,
            runs: [],
          }
        : null,
    citations: [
      {
        title: "Review snapshot",
        description:
          "Illustrative repository, branch and revision. This sample is not evidence from a connected repository.",
        reference: `${owner.repositoryName} / ${owner.branch} / ${owner.commit}`,
        url: null,
      },
    ],
  }),
)

// A UI snapshot keeps sample concerns separate from the saved domain definitions.
export const reviewFindings: ReviewWorkspaceViewModel = {
  findings: descriptions
    .filter((item) => !["006", "007"].includes(item.id))
    .map((item) => ({
      id: `FND-${item.id}`,
      owner,
      origin:
        item.id === "005"
          ? { kind: "Direct" as const }
          : { kind: "AcceptedFlag" as const, flagId: `FLG-${item.id}` },
      initialContentRevisionId: `REV-${item.id}-1`,
      currentContentRevisionId: `REV-${item.id}-1`,
      createdAt,
      updatedAt: createdAt,
    })),
  flags: ["006", "007"].map((id) => ({
    id: `FLG-${id}`,
    owner,
    state: "Raised",
    contentRevisionId: `REV-${id}-1`,
    raisedAt: createdAt,
    findingId: null,
  })),
  contentRevisions,
  remarks: descriptions
    .filter((item) => !["006", "007"].includes(item.id))
    .map((item) => ({
      findingId: `FND-${item.id}`,
      body: item.comment,
      path: item.path,
      lineLabel: item.id === "001" ? "46-47" : String(item.firstLine),
      publicationStatus: ["002", "004"].includes(item.id)
        ? "Posted"
        : item.id === "003"
          ? "Needs linking"
          : "Not posted",
      categoryDraft: item.category,
    })),
  archivedFindingIds: ["FND-008"],
}
