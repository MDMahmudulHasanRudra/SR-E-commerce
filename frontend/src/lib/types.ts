export type DashboardData = {
  totalSales: number;
  revenue: number;
  orders: number;
  pendingOrders: number;
  products: number;
  lowStockCount: number;
  customers: number;
  averageOrderValue: number;
  revenueLast30: number;
  revenuePrevious30: number;
  salesTrend: { date: string; revenue: number; orders: number }[];
  topProducts: ProductPerformance[];
  recentTransactions: {
    type: string;
    reference: string;
    counterparty: string;
    amount: number;
    status: string;
    at: string;
  }[];
  alerts: { level: string; title: string; detail?: string | null; action?: string | null }[];
  currencyCode: string;
  generatedAtUtc: string;
  rangeFrom: string;
  rangeTo: string;
  previousFrom: string;
  previousTo: string;
  revenueInRange: number;
  revenuePreviousRange: number;
  ordersInRange: number;
  ordersPreviousRange: number;
  averageOrderValueInRange: number;
  averageOrderValuePreviousRange: number;
  salesByCategory: { category: string; revenue: number; units: number; share: number }[];
};

export type BulkResult = {
  affected: number;
  errors: string[];
};

export type NotificationItem = {
  id: string;
  kind: string;
  title: string;
  body?: string | null;
  link?: string | null;
  isRead: boolean;
  createdAtUtc: string;
  readAtUtc?: string | null;
};

export type NotificationFeed = {
  unreadCount: number;
  items: NotificationItem[];
};

export type PriceListEntry = {
  id: string;
  customerId?: string | null;
  customerName?: string | null;
  tag?: string | null;
  variantId: string;
  productName: string;
  variantName: string;
  sku: string;
  listPrice: number;
  price: number;
  isActive: boolean;
  note?: string | null;
  /** Quantity break this price starts at; 1 means "any quantity". */
  minQuantity: number;
  createdAtUtc: string;
};

export type PriceListEntryInput = {
  customerId: string | null;
  tag: string | null;
  variantId: string;
  price: number;
  isActive: boolean;
  note: string | null;
  minQuantity: number;
};

export type GiftCardTransaction = {
  id: string;
  type: string;
  amount: number;
  balanceAfter: number;
  orderId?: string | null;
  note?: string | null;
  createdAtUtc: string;
};

export type GiftCard = {
  id: string;
  code: string;
  initialBalance: number;
  balance: number;
  customerId?: string | null;
  customerName?: string | null;
  expiresAtUtc?: string | null;
  status: string;
  note?: string | null;
  createdAtUtc: string;
  transactions: GiftCardTransaction[];
};

export type LoyaltyTransaction = {
  id: string;
  points: number;
  balanceAfter: number;
  reason: string;
  orderId?: string | null;
  createdAtUtc: string;
};

/** Per-workspace switches for scheduled reorder, email alerts and loyalty. */
export type AutomationSettings = {
  autoReorderEnabled: boolean;
  autoReorderSupplierId?: string | null;
  autoReorderIntervalMinutes: number;
  lastAutoReorderAtUtc?: string | null;
  emailNewOrders: boolean;
  emailLowStock: boolean;
  emailUnpaidOrders: boolean;
  emailWebhookFailures: boolean;
  loyaltyEnabled: boolean;
  loyaltyEarnRate: number;
  loyaltyRedemptionEnabled: boolean;
  loyaltyPointValue: number;
  emailConfigured: boolean;
  emailHost?: string | null;
  emailFrom: string;
};

export type TestEmailResult = {
  configured: boolean;
  queued: boolean;
  to?: string | null;
  reason?: string | null;
};

export type SupplierAnalyticsRow = {
  supplierId: string;
  supplierName: string;
  purchaseOrders: number;
  orderedTotal: number;
  receivedValue: number;
  paidTotal: number;
  outstanding: number;
  linesOrdered: number;
  linesReceived: number;
  fillRatePct: number;
  averageLeadTimeDays?: number | null;
  lateDeliveries: number;
};

export type PurchasingAnalytics = {
  from: string;
  to: string;
  summary: {
    purchaseOrders: number;
    orderedTotal: number;
    receivedValue: number;
    paidTotal: number;
    outstanding: number;
    fillRatePct: number;
    averageLeadTimeDays?: number | null;
    lateDeliveries: number;
  };
  suppliers: SupplierAnalyticsRow[];
  ageing: { bucket: string; count: number; amount: number }[];
};

export type MediaAsset = {
  id: string;
  fileName: string;
  url: string;
  contentType: string;
  sizeBytes: number;
  altText?: string | null;
  createdAtUtc: string;
};

export type ReorderDraftResult = {
  purchaseOrder: PurchaseOrderDetail;
  lineCount: number;
  skipped: number;
};

export type ProductListItem = {
  id: string;
  name: string;
  sku: string;
  categoryName?: string | null;
  brandName?: string | null;
  status: string;
  price: number;
  costPrice: number;
  stock: number;
  reserved: number;
  currencyCode: string;
  imageUrl?: string | null;
  isFeatured: boolean;
};

export type Variant = {
  id: string;
  name: string;
  sku: string;
  attributesJson?: string | null;
  price: number;
  costPrice: number;
  isActive: boolean;
  isDefault: boolean;
  onHand: number;
  reserved: number;
};

export type ProductDetail = {
  id: string;
  name: string;
  slug: string;
  sku: string;
  shortDescription?: string | null;
  description?: string | null;
  categoryId?: string | null;
  categoryName?: string | null;
  brandId?: string | null;
  brandName?: string | null;
  status: string;
  costPrice: number;
  basePrice: number;
  compareAtPrice?: number | null;
  taxRate: number;
  currencyCode: string;
  isFeatured: boolean;
  tags?: string | null;
  seoTitle?: string | null;
  seoDescription?: string | null;
  variants: Variant[];
  images: string[];
  totalOnHand: number;
  totalReserved: number;
};

export type Category = {
  id: string;
  name: string;
  slug: string;
  parentId?: string | null;
  description?: string | null;
  isActive: boolean;
  sortOrder: number;
  productCount: number;
};

export type Brand = {
  id: string;
  name: string;
  slug: string;
  logoUrl?: string | null;
  productCount: number;
};

export type StockRow = {
  variantId: string;
  productId: string;
  productName: string;
  variantName: string;
  sku: string;
  warehouseId: string;
  warehouseName: string;
  onHand: number;
  reserved: number;
  available: number;
  reorderPoint: number;
  reorderQuantity: number;
  costPrice: number;
  price: number;
};

export type PriceChange = {
  variantId: string;
  variantName: string;
  sku: string;
  oldPrice: number;
  newPrice: number;
  reason?: string | null;
  changedBy?: string | null;
  changedAtUtc: string;
};

export type Warehouse = {
  id: string;
  name: string;
  code: string;
  address?: string | null;
  isDefault: boolean;
  isActive: boolean;
  variantCount: number;
  unitsOnHand: number;
};

export type StockMovement = {
  id: string;
  warehouseId: string;
  warehouseName: string;
  variantId: string;
  productName: string;
  sku: string;
  type: string;
  quantity: number;
  balanceAfter: number;
  reference?: string | null;
  note?: string | null;
  createdAtUtc: string;
};

export type OrderListItem = {
  id: string;
  orderNumber: string;
  customerName: string;
  customerEmail?: string | null;
  status: string;
  paymentStatus: string;
  fulfillmentStatus: string;
  grandTotal: number;
  currencyCode: string;
  itemCount: number;
  placedAtUtc: string;
};

export type OrderItem = {
  id: string;
  variantId?: string | null;
  productName: string;
  sku: string;
  quantity: number;
  unitPrice: number;
  unitCost: number;
  discountAmount: number;
  taxAmount: number;
  lineTotal: number;
};

export type OrderDetail = {
  id: string;
  orderNumber: string;
  customerId?: string | null;
  customerName: string;
  customerEmail?: string | null;
  customerPhone?: string | null;
  status: string;
  paymentStatus: string;
  fulfillmentStatus: string;
  subtotal: number;
  discountTotal: number;
  taxTotal: number;
  shippingTotal: number;
  grandTotal: number;
  paidTotal: number;
  refundedTotal: number;
  currencyCode: string;
  couponCode?: string | null;
  shippingAddressJson?: string | null;
  notes?: string | null;
  source?: string | null;
  externalOrderId?: string | null;
  placedAtUtc: string;
  confirmedAtUtc?: string | null;
  shippedAtUtc?: string | null;
  deliveredAtUtc?: string | null;
  cancelledAtUtc?: string | null;
  items: OrderItem[];
  events: { id: string; type: string; message?: string | null; createdAtUtc: string }[];
  payments: { id: string; amount: number; method: string; status: string; paidAtUtc: string; reference?: string | null }[];
  refunds: { id: string; amount: number; reason: string; status: string; processedAtUtc: string }[];
  returns: {
    id: string;
    reason: string;
    status: string;
    refundAmount: number;
    createdAtUtc: string;
    processedAtUtc?: string | null;
  }[];
  invoice?: { id: string; invoiceNumber: string; issuedAtUtc: string; dueAtUtc: string; amount: number; status: string } | null;
};

export type CustomerListItem = {
  id: string;
  displayName: string;
  email?: string | null;
  phone?: string | null;
  companyName?: string | null;
  isBusiness: boolean;
  tags?: string | null;
  orderCount: number;
  totalSpent: number;
  lastOrderAtUtc?: string | null;
  externalSource?: string | null;
};

export type Address = {
  id: string;
  type: string;
  line1: string;
  line2?: string | null;
  city: string;
  state?: string | null;
  postalCode?: string | null;
  country: string;
  isDefault: boolean;
};

export type CustomerDetail = {
  id: string;
  displayName: string;
  firstName: string;
  lastName: string;
  email?: string | null;
  phone?: string | null;
  companyName?: string | null;
  notes?: string | null;
  tags?: string | null;
  isBusiness: boolean;
  externalSource?: string | null;
  externalId?: string | null;
  orderCount: number;
  totalSpent: number;
  lastOrderAtUtc?: string | null;
  loyaltyPoints: number;
  addresses: Address[];
  recentOrders: {
    id: string;
    orderNumber: string;
    status: string;
    grandTotal: number;
    currencyCode: string;
    placedAtUtc: string;
  }[];
  createdAtUtc: string;
};

export type Offer = {
  id: string;
  name: string;
  type: string;
  value: number;
  startsAtUtc: string;
  endsAtUtc: string;
  isActive: boolean;
  isLive: boolean;
  appliesToAllProducts: boolean;
  productId?: string | null;
  productName?: string | null;
  categoryId?: string | null;
  categoryName?: string | null;
  minQuantity: number;
};

export type Coupon = {
  id: string;
  code: string;
  type: string;
  value: number;
  minOrderSubtotal: number;
  startsAtUtc: string;
  endsAtUtc: string;
  isActive: boolean;
  isLive: boolean;
  maxRedemptions?: number | null;
  redemptionCount: number;
};

export type OfferBundle = { active: Offer[]; all: Offer[]; coupons: Coupon[] };

export type Supplier = {
  id: string;
  name: string;
  contactName?: string | null;
  email?: string | null;
  phone?: string | null;
  address?: string | null;
  notes?: string | null;
  isActive: boolean;
  openPurchaseOrders: number;
  totalPurchased: number;
};

export type PurchaseOrderListItem = {
  id: string;
  poNumber: string;
  supplierName: string;
  status: string;
  orderDateUtc: string;
  expectedDateUtc?: string | null;
  total: number;
  amountPaid: number;
};

export type PurchaseOrderItem = {
  id: string;
  variantId: string;
  productName: string;
  sku: string;
  quantityOrdered: number;
  quantityReceived: number;
  unitCost: number;
  lineTotal: number;
};

export type PurchaseOrderDetail = {
  id: string;
  poNumber: string;
  supplierId: string;
  supplierName: string;
  status: string;
  orderDateUtc: string;
  expectedDateUtc?: string | null;
  subtotal: number;
  taxTotal: number;
  total: number;
  amountPaid: number;
  currencyCode: string;
  notes?: string | null;
  items: PurchaseOrderItem[];
  receipts: { id: string; receivedAtUtc: string; warehouseId: string; notes?: string | null }[];
};

export type SupplierPayment = {
  id: string;
  supplierId: string;
  supplierName: string;
  purchaseOrderId?: string | null;
  amount: number;
  currencyCode: string;
  fxRate: number;
  bdtAmount: number;
  method: string;
  reference?: string | null;
  paidAtUtc: string;
};

export type FinanceSummary = {
  revenue: number;
  refunds: number;
  expenses: number;
  netRevenue: number;
  receivables: number;
  payables: number;
  cashCollected: number;
  byMethod: { method: string; amount: number }[];
  daily: { date: string; revenue: number; expenses: number }[];
};

export type Payment = {
  id: string;
  orderId?: string | null;
  orderNumber?: string | null;
  customerId?: string | null;
  customerName?: string | null;
  direction: string;
  method: string;
  amount: number;
  currencyCode: string;
  status: string;
  reference?: string | null;
  notes?: string | null;
  paidAtUtc: string;
};

export type Refund = {
  id: string;
  orderId: string;
  orderNumber: string;
  amount: number;
  reason: string;
  status: string;
  processedAtUtc: string;
};

export type Expense = {
  id: string;
  category: string;
  description: string;
  amount: number;
  paidAtUtc: string;
  method: string;
  reference?: string | null;
};

export type SalesReport = {
  grossSales: number;
  netSales: number;
  discounts: number;
  tax: number;
  shipping: number;
  refunds: number;
  orderCount: number;
  averageOrderValue: number;
  trend: { date: string; revenue: number; orders: number }[];
  byStatus: { status: string; count: number }[];
  byPaymentStatus: { status: string; count: number }[];
  from: string;
  to: string;
};

export type ProductPerformance = {
  productId: string;
  name: string;
  sku: string;
  unitsSold: number;
  revenue: number;
  profit: number;
};

export type CustomerReport = {
  totalCustomers: number;
  newCustomers: number;
  repeatCustomers: number;
  averageLifetimeValue: number;
  trend: { period: string; newCustomers: number; orders: number; revenue: number }[];
  from: string;
  to: string;
};

export type StockReportRow = {
  variantId: string;
  productId: string;
  productName: string;
  sku: string;
  onHand: number;
  reserved: number;
  available: number;
  reorderPoint: number;
  costPrice: number;
  price: number;
  stockValue: number;
  lowStock: boolean;
};

export type CompanySettings = {
  tenantId: string;
  companyName: string;
  tenantSlug: string;
  workspaceId: string;
  workspaceName: string;
  currencyCode: string;
  timeZone: string;
  status: string;
  apiContractVersion: string;
  createdAtUtc: string;
};

export type TeamMember = {
  userId: string;
  email: string;
  fullName: string;
  role: string;
  isActive: boolean;
  lastLoginAtUtc?: string | null;
  createdAtUtc: string;
};

export type TaxRate = {
  id: string;
  name: string;
  rate: number;
  isDefault: boolean;
  isInclusive: boolean;
};

export type AuditLog = {
  id: string;
  action: string;
  entityType: string;
  entityId: string;
  details?: string | null;
  userId?: string | null;
  userName?: string | null;
  createdAtUtc: string;
};

export type IntegrationStatus = {
  provisioningConfigured: boolean;
  connected: boolean;
  hostPlatform: string;
  status: string;
  connectionId?: string | null;
  workspaceId: string;
  workspaceName: string;
  hostCustomerId?: string | null;
  hostProjectId?: string | null;
  webhookUrl?: string | null;
  apiContractVersion: string;
  lastConnectedAtUtc?: string | null;
  lastEventDeliveredAtUtc?: string | null;
  lastError?: string | null;
  activeApiKeys: number;
  pendingEvents: number;
  failedDeliveries: number;
  provisionedAtUtc?: string | null;
};

export type ApiKey = {
  id: string;
  name: string;
  keyPrefix: string;
  scopes: string[];
  isRevoked: boolean;
  lastUsedAtUtc?: string | null;
  createdAtUtc: string;
};

export type CreatedApiKey = { client: ApiKey; key: string };

export type OutboxEvent = {
  id: string;
  tenantId: string;
  workspaceId: string;
  type: string;
  version: number;
  occurredAtUtc: string;
  subjectId: string;
  payloadJson: string;
  status: string;
  attempts: number;
  nextAttemptAtUtc: string;
  deliveredAtUtc?: string | null;
  lastError?: string | null;
};

export type DeliveryLog = {
  id: string;
  outboxEventId: string;
  eventType: string;
  attempt: number;
  success: boolean;
  statusCode?: number | null;
  error?: string | null;
  durationMs: number;
  createdAtUtc: string;
};

export type WorkspaceOption = {
  id?: string;
  workspaceId?: string;
  name: string;
  companyName?: string;
  tenantName?: string;
  role: string;
  currencyCode: string;
  isPrimary: boolean;
};

export type PriceQuoteResponse = {
  quote: {
    variantId: string;
    listPrice: number;
    unitPrice: number;
    offerDiscount: number;
    offerName?: string | null;
    currencyCode: string;
    priceListName?: string | null;
    /** Quantity break the price list name refers to (1 when no tier applies). */
    priceListMinQuantity?: number;
  };
  coupon?: {
    id: string;
    code: string;
    discountAmount: number;
    type: string;
    value: number;
  } | null;
};

export type InvoiceDetail = {
  id: string;
  invoiceNumber: string;
  issuedAtUtc: string;
  dueAtUtc: string;
  amount: number;
  status: string;
};

export type ImportResult = {
  created: number;
  updated: number;
  skipped: number;
  errors: string[];
};

/* ---------------------------------------------------------------- Ledger & Accounting */

export type ExchangeRate = {
  id: string;
  fromCurrency: string;
  toCurrency: string;
  rate: number;
  effectiveDate: string;
  isDefault: boolean;
  note?: string | null;
};

export type AccountHead = {
  id: string;
  type: "Income" | "Expense" | "Cash" | "Bank" | "Other";
  name: string;
  code?: string | null;
  isSystem: boolean;
  isActive: boolean;
};

export type ApprovalRequest = {
  id: string;
  type: string;
  targetId: string;
  summary: string;
  status: "Pending" | "Approved" | "Rejected";
  requestedByUserId?: string | null;
  decidedByUserId?: string | null;
  decisionNote?: string | null;
  createdAtUtc: string;
  decidedAtUtc?: string | null;
};

export type RolePermission = {
  id: string;
  role: "Owner" | "Admin" | "Manager" | "Staff" | "Viewer";
  module: string;
  canView: boolean;
  canAdd: boolean;
  canEdit: boolean;
  canApprove: boolean;
  canExport: boolean;
  canDelete: boolean;
};

export type ShipmentCost = {
  id: string;
  category: "Freight" | "Customs" | "Clearance" | "Other";
  amount: number;
  currency: string;
  fxRate: number;
  bdtAmount: number;
  note?: string | null;
};

export type ShipmentItem = {
  id: string;
  purchaseOrderItemId: string;
  variantId: string;
  sku: string;
  productName: string;
  quantityShipped: number;
};

export type Shipment = {
  id: string;
  purchaseOrderId: string;
  poNumber: string;
  mode: "Sea" | "Air";
  status: "Planned" | "InTransit" | "Arrived" | "PartiallyReceived" | "Received" | "Cancelled";
  reference: string;
  vesselOrFlight?: string | null;
  shippedDateUtc?: string | null;
  expectedArrivalUtc?: string | null;
  receivedDateUtc?: string | null;
  remarks?: string | null;
  totalCostBdt: number;
  costs: ShipmentCost[];
  items: ShipmentItem[];
};

/** One import line with ordered / shipped / in-transit / received kept distinct (spec §4, §22). */
export type ImportPipelineLine = {
  purchaseOrderId: string;
  poNumber: string;
  supplierName: string;
  purchaseOrderItemId: string;
  variantId: string;
  sku: string;
  productName: string;
  quantityOrdered: number;
  quantityShipped: number;
  quantityInTransit: number;
  quantityReceived: number;
  expectedArrivalUtc?: string | null;
  shipmentStatus: string;
};

export type Batch = {
  id: string;
  variantId: string;
  sku: string;
  productName: string;
  warehouseId: string;
  lotNumber: string;
  shipmentId?: string | null;
  quantityReceived: number;
  quantitySold: number;
  quantityAdjusted: number;
  quantityRemaining: number;
  rmbCostPerUnit: number;
  fxRate: number;
  landedCostPerUnit: number;
  allocatedFreightPerUnit: number;
  allocatedCustomsPerUnit: number;
};

/** One customer's open receivable in the Market Due dashboard. */
export type CustomerDueRow = {
  customerId: string | null;
  customerName: string;
  orderCount: number;
  invoiced: number;
  received: number;
  outstanding: number;
  oldestDueUtc?: string | null;
};

export type AgeingBucket = {
  bucket: string;
  amount: number;
  count: number;
};

export type MarketDueSummary = {
  totalOutstanding: number;
  totalInvoiced: number;
  totalReceived: number;
  customerCount: number;
  rows: CustomerDueRow[];
  ageing: AgeingBucket[];
};

export type LedgerEntry = {
  id: string;
  type: string;
  reference: string;
  atUtc: string;
  debit: number;
  credit: number;
  balanceAfter: number;
  note?: string | null;
};

export type CustomerLedger = {
  customerId: string | null;
  customerName: string;
  invoiced: number;
  received: number;
  outstanding: number;
  entries: LedgerEntry[];
};

/** China/supplier ledger row: RMB billed, paid, outstanding + BDT equivalent. */
export type SupplierDueRow = {
  supplierId: string;
  supplierName: string;
  billCount: number;
  rmbBilled: number;
  rmbPaid: number;
  rmbOutstanding: number;
  bdtOutstanding: number;
  lastActivityUtc?: string | null;
};

export type ChinaLedgerSummary = {
  totalRmbBilled: number;
  totalRmbPaid: number;
  totalRmbOutstanding: number;
  totalBdtOutstanding: number;
  defaultRate: number;
  rows: SupplierDueRow[];
};

export type SupplierLedger = {
  supplierId: string;
  supplierName: string;
  billed: number;
  paid: number;
  outstanding: number;
  entries: LedgerEntry[];
};

export type StatementLine = {
  date: string;
  type: string;
  reference: string;
  party: string;
  debit: number;
  credit: number;
  balance: number;
  note?: string | null;
};

export type AccountStatement = {
  accountHead: string;
  fromUtc: string;
  toUtc: string;
  openingBalance: number;
  totalDebit: number;
  totalCredit: number;
  closingBalance: number;
  lines: StatementLine[];
};

export type ExpenseCategory = {
  id: string;
  name: string;
  code?: string | null;
  isActive: boolean;
  sortOrder: number;
  expenseCount: number;
};

export type ExpenseSummaryBucket = {
  period: string;
  total: number;
  count: number;
};

export type ExpenseSummary = {
  total: number;
  count: number;
  byPeriod: ExpenseSummaryBucket[];
  byCategory: ExpenseSummaryBucket[];
};

export type CapitalEntry = {
  id: string;
  type: "OpeningCapital" | "AdditionalCapital" | "Withdrawal";
  amount: number;
  method: string;
  party?: string | null;
  occurredAtUtc: string;
  note?: string | null;
};

export type CapitalSummary = {
  openingCapital: number;
  additionalCapital: number;
  totalWithdrawn: number;
  totalInvested: number;
  stockValue: number;
  marketDue: number;
  cashBalance: number;
  bankBalance: number;
  entryCount: number;
};

export type FundTransfer = {
  id: string;
  fromAccount: string;
  toAccount: string;
  amount: number;
  currencyCode: string;
  fxRate: number;
  bdtAmount: number;
  transferredAtUtc: string;
  reference?: string | null;
  note?: string | null;
};

export type ReconciliationLine = {
  id: string;
  variantId: string;
  sku: string;
  productName: string;
  openingQty: number;
  receivedQty: number;
  soldQty: number;
  returnedQty: number;
  adjustedQty: number;
  transferredQty: number;
  expectedClosing: number;
  physicalCount: number;
  difference: number;
  reason?: string | null;
  responsibleUserId?: string | null;
};

export type Reconciliation = {
  id: string;
  dateUtc: string;
  warehouseId: string;
  warehouseName: string;
  status: "Draft" | "Submitted" | "Approved" | "Rejected";
  notes?: string | null;
  totalExpected: number;
  totalPhysical: number;
  totalDifference: number;
  approvalRequestId?: string | null;
  submittedAtUtc?: string | null;
  approvedAtUtc?: string | null;
  lines: ReconciliationLine[];
};

/** Count sheet preview before saving (spec §12). */
export type ComputedReconciliationLine = {
  variantId: string;
  sku: string;
  productName: string;
  openingQty: number;
  receivedQty: number;
  soldQty: number;
  returnedQty: number;
  adjustedQty: number;
  transferredQty: number;
  expectedClosing: number;
};

export type ProfitLossRow = {
  period: string;
  sales: number;
  cogs: number;
  grossProfit: number;
  expenses: number;
  netProfit: number;
  orders: number;
  units: number;
};

export type ProfitLossReport = {
  fromUtc: string;
  toUtc: string;
  period: string;
  sales: number;
  cogs: number;
  grossProfit: number;
  expenses: number;
  netProfit: number;
  grossMarginPct: number;
  netMarginPct: number;
  orders: number;
  units: number;
  rows: ProfitLossRow[];
};

export type ProductProfitRow = {
  variantId: string;
  sku: string;
  productName: string;
  unitsSold: number;
  price: number;
  revenue: number;
  cogs: number;
  profit: number;
  profitPerUnit: number;
  marginPct: number;
};

/* ---------------------------------------------------------------- Memos, employees & salary */

export type MemoStatus = "Draft" | "Confirmed" | "Cancelled";

export type MemoLine = {
  id: string;
  variantId?: string | null;
  productName: string;
  sku: string;
  quantity: number;
  unitPrice: number;
  discountAmount: number;
  lineTotal: number;
};

export type Memo = {
  id: string;
  memoNumber: string;
  customerId?: string | null;
  customerName: string;
  customerPhone?: string | null;
  customerEmail?: string | null;
  dateUtc: string;
  status: MemoStatus;
  subtotal: number;
  discountTotal: number;
  total: number;
  notes?: string | null;
  confirmedAtUtc?: string | null;
  cancelledAtUtc?: string | null;
  generatedOrderId?: string | null;
  invoiceId?: string | null;
  generatedOrderNumber?: string | null;
  items: MemoLine[];
};

export type MemoLineInput = {
  variantId: string | null;
  productName: string;
  sku: string | null;
  quantity: number;
  unitPrice: number;
  discountAmount: number;
};

export type MemoInput = {
  customerId: string | null;
  customerName: string;
  customerPhone: string | null;
  customerEmail: string | null;
  dateUtc: string | null;
  notes: string | null;
  lines: MemoLineInput[];
};

export type Employee = {
  id: string;
  name: string;
  phone?: string | null;
  email?: string | null;
  designation?: string | null;
  department?: string | null;
  joinedAtUtc?: string | null;
  monthlySalary: number;
  isActive: boolean;
  address?: string | null;
  notes?: string | null;
  totalPaid: number;
  totalAdvance: number;
  pendingAmount: number;
  lastPaidAtUtc?: string | null;
};

export type EmployeeInput = {
  name: string;
  phone: string | null;
  email: string | null;
  designation: string | null;
  department: string | null;
  joinedAtUtc: string | null;
  monthlySalary: number;
  isActive: boolean;
  address: string | null;
  notes: string | null;
};

export type SalaryKind = "Salary" | "Advance" | "Bonus";
export type SalaryStatus = "Pending" | "Paid" | "Cancelled";

export type SalaryPayment = {
  id: string;
  employeeId: string;
  employeeName: string;
  kind: SalaryKind;
  period?: string | null;
  amount: number;
  status: SalaryStatus;
  method: string;
  paidAtUtc?: string | null;
  note?: string | null;
  expenseId?: string | null;
};

export type EmployeeLedger = {
  employeeId: string;
  name: string;
  designation?: string | null;
  monthlySalary: number;
  totalPaid: number;
  totalAdvance: number;
  pendingAmount: number;
  lines: SalaryPayment[];
};

/* ---------------------------------------------------------------- Phase 7 management reports */

export type TopLedgerCustomer = {
  id?: string | null;
  name: string;
  orders: number;
  invoiced: number;
  received: number;
  outstanding: number;
};

export type TopLedgerSupplier = {
  id: string;
  name: string;
  bills: number;
  rmbBilled: number;
  rmbPaid: number;
  rmbOutstanding: number;
  bdtOutstanding: number;
};

export type TopLedgerEmployee = {
  id: string;
  name: string;
  designation?: string | null;
  paid: number;
  advance: number;
  pending: number;
  lastPaidAtUtc?: string | null;
};

export type AllLedgersReport = {
  customers: TopLedgerCustomer[];
  suppliers: TopLedgerSupplier[];
  employees: TopLedgerEmployee[];
  totalReceivable: number;
  totalSupplierDueBdt: number;
  totalEmployeePending: number;
};

export type MoneyFlowLine = {
  id: string;
  atUtc: string;
  kind: "Receipt" | "Payment";
  source: string;
  reference: string;
  counterparty?: string | null;
  method: string;
  amount: number;
};

export type ReceiptsPaymentsReport = {
  fromUtc: string;
  toUtc: string;
  totalReceipts: number;
  totalPayments: number;
  net: number;
  receiptCount: number;
  paymentCount: number;
  lines: MoneyFlowLine[];
};

export type BalanceLine = {
  label: string;
  amount: number;
};

export type BalanceStatement = {
  stockValue: number;
  cashBalance: number;
  bankBalance: number;
  receivables: number;
  supplierPayable: number;
  salaryPayable: number;
  capitalInvested: number;
  netPosition: number;
  asOfUtc: string;
  assets: BalanceLine[];
  liabilities: BalanceLine[];
  equity: BalanceLine[];
};
