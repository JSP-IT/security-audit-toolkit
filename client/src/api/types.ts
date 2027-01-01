// Written by scripts/api-types.mjs from docs/openapi.json. Do not edit.

export interface ActionRequest {
  title: string;
  instructions: string | null;
  assigneeId: string | null;
  dueOn: string | null;
  rowVersion: number;
}

export type ActionStatus = 'open' | 'inProgress' | 'done' | 'verified';

export interface ActionStatusRequest {
  status: ActionStatus;
  rowVersion: number;
}

export interface ActionView {
  id: string;
  riskId: string;
  riskNumber: number;
  riskTitle: string;
  severity: Severity;
  title: string;
  instructions: string;
  assignee: Person | null;
  dueOn: string | null;
  overdue: boolean;
  status: ActionStatus;
  doneAt: string | null;
  rowVersion: number;
}

export interface ActionsFile {
  format: string;
  version: number;
  source: string;
  exportedAt: string;
  actions: ExportedAction[];
}

export interface AdapterView {
  key: string;
  versions: string[];
  categoryKey: string;
}

export interface AssessmentChange {
  title: string;
  scope: string | null;
  summary: string | null;
  leadId: string | null;
  dueOn: string | null;
  rowVersion: number;
}

export interface AssessmentRequest {
  title: string;
  scope: string | null;
  templateId: string;
  leadId: string | null;
  dueOn: string | null;
  copyFromId: string | null;
}

export interface AssessmentRow {
  id: string;
  title: string;
  templateName: string;
  status: AssessmentStatus;
  lead: Person | null;
  dueOn: string | null;
  overdue: boolean;
  createdAt: string;
  completedAt: string | null;
  score: number | null;
  controls: number;
  assessed: number;
}

export type AssessmentStatus = 'inProgress' | 'inReview' | 'completed';

export interface AssessmentView {
  id: string;
  title: string;
  scope: string;
  summary: string;
  templateName: string;
  templateVersion: number;
  status: AssessmentStatus;
  lead: Person | null;
  dueOn: string | null;
  overdue: boolean;
  createdAt: string;
  completedAt: string | null;
  completedBy: string | null;
  score: number | null;
  rowVersion: number;
  items: ItemView[];
}

export interface AttachmentRequest {
  evidenceId: string;
}

export interface AttachmentView {
  evidenceId: string;
  title: string;
  expiresOn: string | null;
}

export interface AuditRow {
  id: number;
  at: string;
  actor: string;
  action: string;
  entityType: string | null;
  entityId: string | null;
  detail: string;
}

export interface AutomaticSignIn {
  redirect: boolean;
  signedOut: boolean;
}

export interface CategoryRequest {
  name: string;
}

export interface CategoryResult {
  key: string;
  name: string;
  met: number;
  partial: number;
  notMet: number;
  notAssessed: number;
  notApplicable: number;
  score: number | null;
}

export interface CategoryView {
  id: string;
  key: string;
  name: string;
  controls: number;
}

export interface CommentRequest {
  body: string;
}

export interface CommentView {
  id: string;
  author: string | null;
  body: string;
  at: string;
  own: boolean;
}

export interface Completeness {
  required: number;
  covered: number;
  expired: number;
}

export interface ControlLink {
  assessmentId: string;
  assessmentTitle: string;
  itemId: string;
  code: string;
  title: string;
}

export interface ControlRequest {
  categoryId: string;
  code: string;
  title: string;
  guidance: string | null;
  weight: number;
  evidenceRequired: boolean;
  frameworks: FrameworkRef[] | null;
}

export type ControlResult = 'notAssessed' | 'met' | 'partial' | 'notMet' | 'notApplicable';

export interface ControlView {
  id: string;
  categoryId: string;
  code: string;
  title: string;
  guidance: string;
  weight: number;
  evidenceRequired: boolean;
  frameworks: FrameworkRef[];
}

export interface Created {
  id: string;
}

export interface Dashboard {
  latest: LatestAssessment | null;
  scores: ScorePoint[];
  risks: SeverityCount[];
  riskMonths: RiskMonth[];
  categories: CategoryResult[];
  evidence: Completeness;
  openActions: number;
  overdueActions: number;
  overdueAssessments: number;
  openAssessments: number;
  expiredEvidence: number;
  expiringEvidence: number;
  pendingVerification: number;
  acceptedRisks: number;
  newFindings: number;
  due: DueItem[];
  onboarding: Onboarding;
}

export interface DecisionRequest {
  decision: string;
  note: string | null;
  until: string | null;
  rowVersion: number;
}

export interface DeliveryRow {
  id: string;
  event: string;
  subject: string;
  status: DeliveryStatus;
  attempts: number;
  httpStatus: number | null;
  error: string | null;
  reportLeftOut: boolean;
  createdAt: string;
  lastAttemptAt: string | null;
  nextAttemptAt: string | null;
}

export type DeliveryStatus = 'pending' | 'delivered' | 'failed';

export interface DueItem {
  kind: string;
  id: string;
  title: string;
  dueOn: string;
  person: string | null;
}

export interface EvidenceBrief {
  id: string;
  title: string;
  expiresOn: string | null;
  expired: boolean;
}

export interface EvidenceChange {
  title: string;
  description: string | null;
  ownerId: string | null;
  collectedOn: string;
  expiresOn: string | null;
  rowVersion: number;
}

export interface EvidenceLinkRequest {
  evidenceId: string;
}

export interface EvidenceRow {
  id: string;
  title: string;
  owner: Person | null;
  collectedOn: string;
  expiresOn: string | null;
  state: string;
  versions: number;
  fileName: string;
  size: number;
  controls: number;
  risks: number;
}

export interface EvidenceView {
  id: string;
  title: string;
  description: string;
  owner: Person | null;
  collectedOn: string;
  expiresOn: string | null;
  state: string;
  rowVersion: number;
  versions: VersionView[];
  controls: ControlLink[];
  risks: RiskLink[];
}

export interface ExportChoices {
  actions: ExportedAction[];
  total: number;
}

export interface ExportRequest {
  ids: string[];
}

export interface ExportedAction {
  id: string;
  title: string;
  instructions: string;
  dueOn: string | null;
  severity: Severity;
  risk: ExportedRisk;
  url: string | null;
}

export interface ExportedRisk {
  number: number;
  title: string;
}

export interface FileControl {
  categoryKey: string;
  categoryName: string;
  code: string;
  title: string;
  guidance: string | null;
  weight: number;
  evidenceRequired: boolean;
  frameworks: FrameworkRef[] | null;
}

export interface FindingRisk {
  title: string;
  description: string | null;
  likelihood: number;
  impact: number;
  ownerId: string | null;
  dueOn: string | null;
  remediation: string | null;
}

export type FindingStatus = 'new' | 'riskCreated' | 'dismissed';

export interface FindingStatusRequest {
  status: FindingStatus;
}

export interface FindingView {
  id: string | null;
  severity: Severity;
  code: string;
  title: string;
  detail: string;
  categoryKey: string;
  status: FindingStatus;
  riskId: string | null;
}

export interface FrameworkRef {
  framework: string;
  reference: string;
}

export type IFormFile = string;

export interface ImportRow {
  id: string;
  adapter: string;
  formatVersion: string;
  fileName: string;
  outcome: string;
  findings: number;
  newFindings: number;
  importedBy: string | null;
  importedAt: string;
}

export interface ImportView {
  id: string;
  adapter: string;
  formatVersion: string;
  toolVersion: string | null;
  fileName: string;
  sha256: string;
  outcome: string;
  facts: Record<string, string>;
  evidenceId: string | null;
  evidenceTitle: string | null;
  importedBy: string | null;
  importedAt: string;
  findings: FindingView[];
}

export interface Info {
  version: string;
  needsSetup: boolean;
  demo: boolean;
  maxUploadBytes: number;
  localLogin: boolean;
  singleSignOn: SingleSignOnInfo | null;
}

export interface ItemChangeView {
  at: string;
  by: string;
  from: ControlResult;
  to: ControlResult;
  notes: string;
}

export interface ItemRequest {
  result: ControlResult;
  notes: string | null;
  rowVersion: number;
}

export interface ItemView {
  id: string;
  categoryKey: string;
  categoryName: string;
  code: string;
  title: string;
  guidance: string;
  weight: number;
  evidenceRequired: boolean;
  frameworks: FrameworkRef[];
  result: ControlResult;
  notes: string;
  assessedBy: string | null;
  assessedAt: string | null;
  rowVersion: number;
  evidence: EvidenceBrief[];
  riskIds: string[];
}

export interface JoinRequest {
  userId: string;
  role: Role;
}

export interface LatestAssessment {
  id: string;
  title: string;
  status: AssessmentStatus;
  score: number | null;
  previous: number | null;
  createdAt: string;
  completedAt: string | null;
}

export interface LinkInfo {
  name: string;
  email: string;
}

export interface LinkPasswordRequest {
  token: string;
  password: string;
}

export interface LinkRequest {
  token: string;
}

export interface LinkToken {
  userId: string;
  token: string | null;
}

export interface MatrixCell {
  likelihood: number;
  impact: number;
  count: number;
}

export interface Me {
  id: string;
  name: string;
  email: string;
  language: string;
  isPlatformAdmin: boolean;
  totpEnabled: boolean;
  hasPassword: boolean;
  singleSignOn: boolean;
  organizations: OrgRole[];
}

export interface MemberRequest {
  name: string;
  email: string;
  role: Role;
}

export interface MemberView {
  userId: string;
  name: string;
  email: string;
  role: Role;
  pending: boolean;
  disabled: boolean;
  totpEnabled: boolean;
  singleSignOn: boolean;
  roleFromProvider: boolean;
  lastSignInAt: string | null;
}

export interface NamedWebhookRequest {
  name: string;
  url: string;
  enabled: boolean;
  assessmentCompleted: boolean;
  riskCritical: boolean;
  includeReport: boolean;
  secret: string | null;
}

export interface NewSecret {
  secret: string | null;
}

export interface NewToken {
  id: string;
  token: string;
}

export interface NewWebhook {
  id: string;
  secret: string | null;
}

export interface Onboarding {
  dismissed: boolean;
  members: boolean;
  assessment: boolean;
  evidence: boolean;
  risk: boolean;
  report: boolean;
}

export interface OrgRole {
  id: string;
  name: string;
  role: Role;
}

export interface OrgSettings {
  mediumFrom?: number;
  highFrom?: number;
  criticalFrom?: number;
  likelihoodNames?: string[];
  impactNames?: string[];
  separateVerifier?: boolean;
  assessmentRetentionMonths?: number | null;
  evidenceRetentionDays?: number | null;
  auditRetentionDays?: number | null;
  redactionTerms?: string[];
  onboardingDismissed?: boolean;
}

export interface OrganizationChange {
  name: string;
  businessId: string | null;
  industry: string | null;
  settings: OrgSettings;
}

export interface OrganizationRequest {
  name: string;
  businessId: string | null;
  industry: string | null;
  language: string;
}

export interface OrganizationRow {
  id: string;
  name: string;
  industry: string | null;
  createdAt: string;
  members: number;
  assessments: number;
  overdueAssessments: number;
  openRisks: number;
  criticalRisks: number;
  latestScore: number | null;
  isMember: boolean;
}

export interface OrganizationView {
  id: string;
  name: string;
  businessId: string | null;
  industry: string | null;
  language: string;
  role: Role;
  settings: OrgSettings;
}

export interface PagedOfActionView {
  items: ActionView[];
  total: number;
  page: number;
  pageSize: number;
}

export interface PagedOfAssessmentRow {
  items: AssessmentRow[];
  total: number;
  page: number;
  pageSize: number;
}

export interface PagedOfAuditRow {
  items: AuditRow[];
  total: number;
  page: number;
  pageSize: number;
}

export interface PagedOfDeliveryRow {
  items: DeliveryRow[];
  total: number;
  page: number;
  pageSize: number;
}

export interface PagedOfEvidenceRow {
  items: EvidenceRow[];
  total: number;
  page: number;
  pageSize: number;
}

export interface PagedOfImportRow {
  items: ImportRow[];
  total: number;
  page: number;
  pageSize: number;
}

export interface PagedOfRiskRow {
  items: RiskRow[];
  total: number;
  page: number;
  pageSize: number;
}

export interface PagedOfUserRow {
  items: UserRow[];
  total: number;
  page: number;
  pageSize: number;
}

export interface PasswordRequest {
  current: string;
  password: string;
}

export interface Person {
  id: string;
  name: string;
}

export interface Preview {
  adapter: string;
  formatVersion: string;
  toolVersion: string | null;
  title: string;
  outcome: string;
  facts: Record<string, string>;
  categoryKey: string;
  findings: FindingView[];
  importedBefore: string | null;
}

export interface ProfileRequest {
  name: string | null;
  language: string;
}

export interface RecoveryCodes {
  codes: string[];
}

export interface RiskChange {
  title: string;
  description: string | null;
  categoryId: string | null;
  likelihood: number;
  impact: number;
  ownerId: string | null;
  dueOn: string | null;
  remediation: string | null;
  rowVersion: number;
}

export interface RiskLink {
  id: string;
  number: number;
  title: string;
}

export interface RiskMonth {
  month: string;
  open: number;
  closed: number;
}

export interface RiskRequest {
  title: string;
  description: string | null;
  categoryId: string | null;
  likelihood: number;
  impact: number;
  ownerId: string | null;
  dueOn: string | null;
  remediation: string | null;
  itemId: string | null;
}

export interface RiskRow {
  id: string;
  number: number;
  title: string;
  category: string | null;
  likelihood: number;
  impact: number;
  score: number;
  severity: Severity;
  status: RiskStatus;
  owner: Person | null;
  dueOn: string | null;
  overdue: boolean;
  actions: number;
  openActions: number;
  createdAt: string;
}

export type RiskStatus = 'open' | 'inTreatment' | 'pendingVerification' | 'closed' | 'accepted';

export interface RiskView {
  id: string;
  number: number;
  title: string;
  description: string;
  categoryId: string | null;
  category: string | null;
  likelihood: number;
  impact: number;
  score: number;
  severity: Severity;
  status: RiskStatus;
  owner: Person | null;
  dueOn: string | null;
  overdue: boolean;
  remediation: string;
  acceptanceReason: string | null;
  acceptedUntil: string | null;
  decidedBy: string | null;
  decidedAt: string | null;
  closingNote: string | null;
  source: SourceItem | null;
  createdAt: string;
  closedAt: string | null;
  rowVersion: number;
  canEdit: boolean;
  actions: ActionView[];
  comments: CommentView[];
  attachments: AttachmentView[];
  history: AuditRow[];
}

export type Role = 'viewer' | 'contributor' | 'auditor' | 'orgAdmin';

export interface RoleRequest {
  role: Role;
}

export interface ScheduleRequest {
  title: string;
  templateId: string;
  leadId: string | null;
  intervalMonths: number;
  nextDueOn: string;
  leadDays: number;
  enabled: boolean;
}

export interface ScheduleView {
  id: string;
  title: string;
  templateId: string;
  templateName: string;
  lead: Person | null;
  intervalMonths: number;
  nextDueOn: string;
  leadDays: number;
  enabled: boolean;
}

export interface ScorePoint {
  assessmentId: string;
  title: string;
  completedAt: string;
  score: number;
}

export interface SecretRequest {
  secret: string | null;
}

export interface SessionInfo {
  id: string;
  createdAt: string;
  lastSeenAt: string;
  userAgent: string | null;
  current: boolean;
}

export interface SetupRequest {
  code: string;
  name: string;
  email: string;
  password: string;
  language: string;
}

export type Severity = 'low' | 'medium' | 'high' | 'critical';

export interface SeverityCount {
  severity: Severity;
  count: number;
}

export interface SignInAnswer {
  needsCode: boolean;
}

export interface SignInRequest {
  email: string;
  password: string;
  code: string | null;
}

export interface SignOutAnswer {
  redirect: string | null;
}

export interface SingleSignOnInfo {
  name: string | null;
}

export interface SourceItem {
  assessmentId: string;
  assessmentTitle: string;
  code: string;
  title: string;
}

export interface StatusRequest {
  status: AssessmentStatus;
}

export interface Summary {
  version: number;
  items: SummaryItem[];
  keys?: SummaryKey[] | null;
}

export interface SummaryItem {
  key: string;
  value: number;
  unit: string;
  attention: boolean;
  path: string;
}

export interface SummaryKey {
  key: string;
  name: string;
  expiresOn: string;
  path: string;
}

export interface TemplateFile {
  format: string;
  version: number;
  name: string;
  description: string | null;
  controls: FileControl[];
}

export interface TemplateRequest {
  name: string;
  description: string | null;
  archived: boolean;
  rowVersion: number;
  controls: ControlRequest[];
}

export interface TemplateRow {
  id: string;
  name: string;
  description: string;
  version: number;
  archived: boolean;
  controls: number;
  updatedAt: string;
}

export interface TemplateView {
  id: string;
  name: string;
  description: string;
  version: number;
  archived: boolean;
  rowVersion: number;
  controls: ControlView[];
}

export interface TokenRequest {
  name: string;
  days: number;
}

export interface TokenView {
  id: string;
  name: string;
  createdAt: string;
  expiresAt: string;
  lastUsedAt: string | null;
}

export interface TotpRequest {
  password: string;
  code: string;
}

export interface TotpStart {
  secret: string;
  uri: string;
}

export interface UserChange {
  disabled: boolean;
  isPlatformAdmin: boolean;
}

export interface UserRequest {
  name: string;
  email: string;
  language: string;
  isPlatformAdmin: boolean;
}

export interface UserRow {
  id: string;
  name: string;
  email: string;
  isPlatformAdmin: boolean;
  disabled: boolean;
  pending: boolean;
  totpEnabled: boolean;
  singleSignOn: boolean;
  lastSignInAt: string | null;
  organizations: string[];
}

export interface VersionView {
  id: string;
  number: number;
  fileName: string;
  size: number;
  sha256: string;
  encrypted: boolean;
  note: string;
  uploadedBy: string | null;
  uploadedAt: string;
  redactable: boolean;
}

export interface WebhookRequest {
  url: string;
  enabled: boolean;
  assessmentCompleted: boolean;
  riskCritical: boolean;
  includeReport: boolean;
  secret: string | null;
}

export interface WebhookRow {
  id: string;
  name: string;
  url: string;
  enabled: boolean;
  assessmentCompleted: boolean;
  riskCritical: boolean;
  includeReport: boolean;
  secretCreatedAt: string;
  failedLately: number;
}

export interface WebhookView {
  url: string;
  enabled: boolean;
  assessmentCompleted: boolean;
  riskCritical: boolean;
  includeReport: boolean;
  secretCreatedAt: string | null;
}
