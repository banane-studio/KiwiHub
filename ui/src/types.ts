export interface ProfileInfo {
  name: string;
  mods: number;
  enabled: number;
  active: boolean;
}

export interface SourceInfo {
  id: string;
  name: string;
}

export interface GameInfo {
  key: string;
  name: string;
  exe: string;
  exeExists: boolean;
  kind: "thunderstore" | "minecraft";
  loaderId: string;
  loaderName: string;
  community: string;
  origin: string;
  originLabel: string;
  engine: string;
  engineLabel: string;
  antiCheat: string;
  steamAppId: number | null;
  steamMode: number;
  minecraftLoader: string;
  minecraftVersion: string;
  minecraftLaunchVersion: string;
  minecraftUsername: string;
  minecraftMemoryMb: number;
  minecraftJavaPath: string;
  minecraftJvmArgs: string;
  modrinthProjectType: string;
  nexusGameDomain: string;
  curseForgeGameId: number | null;
  curseForgeClassId: number | null;
  launchModdedArgs: string;
  launchVanillaArgs: string;
  profileRoot: string;
  lastProfile: string | null;
  profiles: ProfileInfo[];
  activeProfile: string | null;
  sources: SourceInfo[];
  isMinecraft: boolean;
  isModdable: boolean;
  artworkDataUrl: string;
}

export interface SettingsInfo {
  autoScan: boolean;
  autoCheckUpdates: boolean;
  autoCheckAppUpdates: boolean;
  lastSeenAppNotesVersion: string | null;
  lastAppUpdateCheckUtc: string | null;
  cfKeySet: boolean;
  nexusKeySet: boolean;
  nexusKeyState: string;
  nexusDownloadMode: string;
  version: string;
  dataRoot: string;
  logFile: string;
  scanCacheCount: number;
  ignoredCount: number;
  lastDeepScan: string | null;
  worldBackups: boolean;
  worldBackupKeep: number;
  worldBackupMaxMb: number;
  modSources: SourceInfo[];
  priceEnabled: boolean;
  priceCountry: string;
  priceProviderOrder: string[];
  priceSteamEnabled: boolean;
  itadKeySet: boolean;
}

export interface PriceOffer {
  store: string;
  price: number;
  regularPrice: number;
  currency: string;
  discountPercent: number;
  url: string;
}

export interface PriceResult {
  status: string;
  message: string;
  provider: string;
  providerLabel: string;
  attribution: string;
  gameTitle: string;
  currency: string;
  historicalLow: number | null;
  historicalLowCurrency: string;
  offers: PriceOffer[];
  fromCache: boolean;
  fetchedAtUtc: string;
}

export interface PromoStore {
  id: string;
  name: string;
}

export interface PromoDeal {
  gameId: string;
  title: string;
  steamAppId: number | null;
  storeId: string;
  store: string;
  price: number;
  regularPrice: number;
  currency: string;
  discountPercent: number;
  rating: number | null;
  thumb: string;
  url: string;
  inLibrary: boolean;
}

export interface PromoCatalogResult {
  status: string;
  message: string;
  provider: string;
  providerLabel: string;
  attribution: string;
  currency: string;
  deals: PromoDeal[];
  stores: PromoStore[];
  page: number;
  pageSize: number;
  totalPages: number;
  hasMore: boolean;
  fromCache: boolean;
  fetchedAtUtc: string;
}

export interface PromoGameDetail {
  status: string;
  message: string;
  provider: string;
  providerLabel: string;
  attribution: string;
  gameId: string;
  title: string;
  steamAppId: number | null;
  thumb: string;
  currency: string;
  historicalLow: number | null;
  historicalLowCurrency: string;
  offers: PriceOffer[];
  inLibrary: boolean;
  fromCache: boolean;
  fetchedAtUtc: string;
}

export interface PriceWatchItem {
  gameId: string;
  title: string;
  steamAppId: number | null;
  thumb: string;
  targetPrice: number | null;
  lastPrice: number | null;
  regularPrice: number | null;
  discountPercent: number | null;
  store: string;
  belowTarget: boolean;
  addedAtUtc: string | null;
  lastCheckedUtc: string | null;
}

export interface PriceWatchState {
  status: string;
  message: string;
  items: PriceWatchItem[];
  badgeCount: number;
  checkedNow: boolean;
  checkedCount: number;
  lastCheckUtc: string | null;
}

export interface ModuleMenu {
  id: string;
  label: string;
  icon: string;
  order: number;
}

export interface ModuleInfo {
  id: string;
  name: string;
  version: string;
  description: string;
  permissions: string[];
  entry: string;
  menu: ModuleMenu | null;
  builtIn: boolean;
  enabled: boolean;
}

export interface WebRecentItem {
  url: string;
  title: string;
  domain: string;
}

export interface WebState {
  enabled: boolean;
  created: boolean;
  visible: boolean;
  url: string;
  title: string;
  canGoBack: boolean;
  canGoForward: boolean;
  loading: boolean;
  error: string;
  blockedRequests: number;
  recent: WebRecentItem[];
}

export interface WebPrefs {
  trackingLevel: string;
  adBlockEnabled: boolean;
  keepWebPageInBackground: boolean;
  favoriteGames: string[];
}

export interface AppState {
  version: string;
  games: GameInfo[];
  activeGameKey: string | null;
  activeProfile: string | null;
  favorites: string[];
  settings: SettingsInfo;
  modules: ModuleInfo[];
  webPrefs: WebPrefs;
  releaseNotes: string;
}

export interface AppUpdateInfo {
  checked: boolean;
  available: boolean;
  latestVersion: string | null;
  notes: string;
  assetName: string;
  assetSize: number;
  downloadable: boolean;
  downloaded: boolean;
  message: string;
}

export interface CatalogItem {
  sourceId: string;
  id: string;
  name: string;
  author: string;
  summary: string;
  iconUrl: string;
  pageUrl: string;
  updated: string;
  created: string;
  downloads: number;
  categories: string[];
  deprecated: boolean;
  nsfw: boolean;
  serverUnsupported?: boolean;
  gameVersions: string[];
  version: string;
  fileSize: number;
  incompatible: boolean;
  compatibility: string;
}

export interface CatalogPayload {
  gameKey: string;
  sourceId: string;
  message: string;
  offline: boolean;
  fromCache: boolean;
  stale: boolean;
  page?: number;
  pageSize?: number;
  totalHits?: number;
  hasMore?: boolean;
  needsKey?: boolean;
  settingsTarget?: string;
  capabilities?: CatalogCapabilities;
  categoryOptions?: CatalogCategoryOption[];
  mods: CatalogItem[];
}

export interface CatalogCategoryOption { id: string; name: string }
export interface CatalogCapabilities { serverSearch: boolean; sortFields: string[]; sortDirection: boolean; categories: boolean; excludeCategories: boolean; loaders: boolean; contentTypes: boolean; minDownloads: boolean; freshness: boolean; maxCategories: number }
export interface CatalogSearchRequest { query?: string; sort?: string; descending?: boolean; categories?: string[]; excludeCategories?: string[]; loaders?: string[]; contentTypes?: string[]; minDownloads?: number; updatedWithinDays?: number; page?: number; pageSize?: number }

export interface ModVersionInfo {
  version: string;
  date: string;
  size: number;
  gameVersion: string;
}

export interface DependencyInfo {
  id: string;
  name: string;
  installed: boolean;
  version: string;
}

export interface ModDetailsPayload {
  modId: string;
  sourceId: string;
  markdown: string;
  sourceUrl: string;
  images: { url: string; caption: string }[];
  versions: ModVersionInfo[];
  latestVersion: string;
  dependencies: DependencyInfo[];
  compatible: boolean;
  compatibility: string;
  pageUrl: string;
}

export interface InstalledItem {
  name: string;
  fullName: string;
  projectId: string;
  source: string;
  sourceName: string;
  version: string;
  fileId?: string;
  author?: string;
  pageUrl?: string;
  enabled: boolean;
  pinned: boolean;
  files: string[];
  installedAt: string;
}

export interface DoctorAction {
  label: string;
  action: string;
}

export interface DoctorCheck {
  id: string;
  level: "ok" | "warn" | "error";
  title: string;
  detail: string;
  fix: string | null;
  items: string[];
  actions: DoctorAction[];
}

export interface DoctorPayload {
  gameKey: string;
  gameName: string;
  profile: string;
  ok: number;
  warn: number;
  error: number;
  checks: DoctorCheck[];
}

export interface DoctorFixResult {
  messages: string[];
  errors: string[];
  doctor: DoctorPayload;
  state: AppState;
}

export interface LooseModInfo {
  fileName: string;
  name: string;
  id: string;
  version: string;
  loader: string;
  authors: string;
  dependencies: string[];
  size: number;
}

export interface LooseModsPayload {
  mods: LooseModInfo[];
  totalJars: number;
  tracked: number;
  dir: string;
}

export interface AdoptResult {
  adopted: string[];
  error: string | null;
  loose: LooseModsPayload;
  installed: InstalledPayload;
}

export interface TrashEntry {
  id: string;
  kind: "profile" | "mod" | string;
  gameKey: string;
  gameName: string;
  profile: string;
  label: string;
  createdAtUtc: string;
  size: number;
}

export interface TrashList {
  entries: TrashEntry[];
  totalBytes: number;
}

export interface TrashModHistoryItem {
  id: string;
  source: string;
  projectId: string;
  name: string;
  version: string;
  createdAtUtc: string;
}

export interface TrashRestoreResult {
  message: string;
  trash: TrashList;
  state: AppState;
  installed: InstalledPayload;
}

export interface StatsInfo {
  dataRoot: string;
  cacheBytes: number;
  catalogCacheBytes: number;
  webView2Bytes: number;
  trashBytes: number;
  backupsBytes: number;
  oldBackupsBytes: number;
  profilesBytes: number;
  logBytes: number;
  trashCount: number;
  oldBackups: number;
  games: number;
  profiles: number;
  installedMods: number;
}

export interface ImportDropResult {
  imported: string[];
  error?: string | null;
  state: AppState;
}

export interface InstalledPayload {
  mods: InstalledItem[];
  profile: string | null;
  packName?: string | null;
  packVersion?: string | null;
  launchVersion?: string | null;
}

export interface PackImportResult {
  ok: boolean;
  message: string;
  profile: string;
  packName: string;
  packVersion: string;
  mcVersion: string;
  loader: string;
  launchVersion: string;
  launchVersionFound: boolean;
  mods: number;
  errors: string[];
  state: AppState;
  installed: InstalledPayload;
}

export interface CrashLog {
  name: string;
  path: string;
  size: number;
}

export interface CrashSuspect {
  name: string;
  source: string;
  projectId: string;
  version: string;
  hits: number;
  inError: boolean;
  files: string[];
}

export interface CrashReport {
  found: boolean;
  summary: string;
  message: string;
  logs: CrashLog[];
  errors: string[];
  suspects: CrashSuspect[];
  notes: string[];
}

export interface GameLogLine {
  n: number;
  text: string;
  level: "info" | "warn" | "error" | string;
}

export interface GameStatus {
  running: boolean;
  game?: string | null;
  profile?: string | null;
  hasConsole?: boolean;
  exitCode?: number | null;
  logFile?: string | null;
  startedAtUtc?: string | null;
  tail?: GameLogLine[];
}

export interface LoaderVersions {
  loader: string;
  mcVersion: string;
  versions: string[];
  error: string;
}

export interface LoaderInstall {
  ok: boolean;
  message: string;
  versionId: string;
  output: string[];
  state: AppState;
}

export interface MigrationMod {
  name: string;
  source: string;
  projectId: string;
  version: string;
  reason: string;
}

export interface MigrationPreview {
  sourceProfile: string;
  targetLaunchVersion: string;
  targetMc: string;
  targetLoader: string;
  compatible: MigrationMod[];
  incompatible: MigrationMod[];
  local: string[];
  error: string;
}

export interface MigrationCreate {
  ok: boolean;
  message: string;
  profile: string;
  installed: number;
  errors: string[];
  state: AppState;
}

export interface CollectionInfo {
  name: string;
  gameKey: string;
  sourceId: string;
  items: { sourceId: string; modId: string; name: string }[];
  createdAtUtc: string;
}

export interface GlobalSearchItem {
  kind: "catalog" | "installed" | string;
  sourceId: string;
  sourceName: string;
  id: string;
  name: string;
  author: string;
  summary: string;
  iconUrl: string;
  gameKey?: string | null;
  gameName: string;
}

export interface GlobalSearchGroup {
  label: string;
  items: GlobalSearchItem[];
}

export interface GlobalSearchResult {
  query: string;
  groups: GlobalSearchGroup[];
  errors: string[];
}

export interface ExternalProfile {
  path: string;
  source: string;
  sourceLabel: string;
  name: string;
  gameGuess: string;
  matchedGameKey?: string | null;
  matchedGameName: string;
  isMinecraft: boolean;
  modCount: number;
}

export interface ProfileDiffMod {
  name: string;
  source: string;
  projectId: string;
  version: string;
  otherVersion: string;
}

export interface ProfileCompare {
  profileA: string;
  profileB: string;
  onlyA: ProfileDiffMod[];
  onlyB: ProfileDiffMod[];
  versionDiff: ProfileDiffMod[];
  common: number;
}

export interface ProfileMerge {
  messages: string[];
  errors: string[];
  compare: ProfileCompare;
  state: AppState;
  installed: InstalledPayload;
}

export interface ConfigFile {
  rel: string;
  size: number;
  modifiedUtc: string;
  hasBackup: boolean;
}

export interface ConfigList {
  root: string;
  label: string;
  files: ConfigFile[];
  message: string;
}

export interface ConfigContent {
  rel: string;
  text: string;
  hasBackup: boolean;
  message: string;
}

export interface PackFile {
  name: string;
  size: number;
  isDir: boolean;
}

export interface PacksList {
  resourcepacks: PackFile[];
  shaderpacks: PackFile[];
  resourceDir: string;
  shaderDir: string;
}

export interface PredownloadResult {
  files: number;
  bytes: number;
  errors: string[];
  message: string;
}

export interface McWorld {
  folder: string;
  name: string;
  modifiedUtc: string;
}

export interface WorldBackup {
  name: string;
  world: string;
  size: number;
  createdUtc: string;
}

export interface WorldInfo {
  folder: string;
  name: string;
  modifiedUtc: string;
  size: number;
  lastBackupUtc: string;
  backupCount: number;
  backupBytes: number;
  modifiedSinceBackup: boolean;
  backups: WorldBackup[];
}

export interface WorldsData {
  gameKey: string;
  profile: string;
  savesDir: string;
  backupsRoot: string;
  autoBackup: boolean;
  keep: number;
  maxMb: number;
  backupBytes: number;
  worlds: WorldInfo[];
  message: string;
}

export interface WorldBackupActionResult {
  ok: boolean;
  message: string;
  created: number;
  skipped: number;
  errors: string[];
  data: WorldsData;
}

export interface ShareMod {
  name: string;
  source: string;
  projectId: string;
  version: string;
  versionId: string;
  fileId: string;
  pinned: boolean;
  status: string;
  reason: string;
}

export interface ProfileShareExport {
  ok: boolean;
  code: string;
  codeLength: number;
  codeUsable: boolean;
  json: string;
  filePath: string;
  profile: string;
  mods: number;
  configs: number;
  excludedLocal: number;
  message: string;
}

export interface ProfileSharePreview {
  game: string;
  gameName: string;
  profile: string;
  suggestedName: string;
  loader: string;
  mcVersion: string;
  launchVersion: string;
  compatible: boolean;
  error: string;
  modCount: number;
  resolvable: number;
  unresolved: number;
  configs: number;
  mods: ShareMod[];
  configPaths: string[];
}

export interface ProfileShareImport {
  ok: boolean;
  message: string;
  profile: string;
  installed: number;
  configs: number;
  errors: string[];
  state: AppState;
  installedPayload: InstalledPayload;
}

export interface UnityLoaderStatus {
  applicable: boolean;
  gameKey: string;
  profile: string;
  loaderId: string;
  loaderName: string;
  detectedLoader: string;
  variant: string;
  variantName: string;
  expectedVariant: string;
  expectedVariantName: string;
  installedVersion: string;
  status: string;
  message: string;
  packageId: string;
  canRepair: boolean;
  missingFiles: string[];
  invalidFiles: string[];
  doorstopMissing: string[];
  doorstopTarget: string;
  expectedTarget: string;
}

export interface UnityLoaderVersions {
  loaderId: string;
  packageId: string;
  installedVersion: string;
  latestVersion: string;
  updateAvailable: boolean;
  versions: string[];
  error: string;
}

export interface UnityLoaderAction {
  ok: boolean;
  action: string;
  version: string;
  message: string;
  errors: string[];
  status: UnityLoaderStatus;
  state: AppState;
  installedPayload: InstalledPayload;
}

export interface LocalFileEntry {
  path: string;
  name: string;
  parent: string;
  isDir: boolean;
  isLink: boolean;
  disabled: boolean;
  kind: string;
  size: number;
  modifiedUtc: string;
}

export interface LocalFilesList {
  ok: boolean;
  root: string;
  profile: string;
  exists: boolean;
  truncated: boolean;
  count: number;
  disabledCount: number;
  entries: LocalFileEntry[];
  message: string;
}

export interface LocalFilesResult {
  ok: boolean;
  conflict: boolean;
  canReplace: boolean;
  message: string;
  path: string;
  conflictPath: string;
  affected: number;
}

export interface UpdateInfo {
  source: string;
  projectId: string;
  name: string;
  installedVersion: string;
  latestVersion: string;
}

export interface UpdatesPayload {
  updates: UpdateInfo[];
  checked: number;
  errors: string[];
}

export interface NexusProtocolStatus {
  registered: boolean;
  isOurs: boolean;
  handler: string;
  command: string;
}

export interface NexusQuotaStatus {
  hourlyRemaining: number | null;
  hourlyLimit: number | null;
  dailyRemaining: number | null;
  dailyLimit: number | null;
  hourlyReset: string;
  dailyReset: string;
  updatedAtUtc: string;
}

export interface NexusStatus {
  keySet: boolean;
  keyValid: boolean;
  keyState: string;
  downloadMode: string;
  message: string;
  protocol: NexusProtocolStatus;
  quota: NexusQuotaStatus;
}

export interface NexusGame {
  id: string;
  domainName: string;
  name: string;
  matchedGameKey: string;
  matchedGameName: string;
}

export interface NexusGamesPayload {
  ok: boolean;
  error: string;
  games: NexusGame[];
}

export interface NexusNxmInstaller {
  fileName: string;
  sizeBytes: number;
  sha256: string;
  message: string;
}

export interface NexusNxmResult {
  ok: boolean;
  message: string;
  errorKind?: string;
  modName: string;
  version: string;
  gameKey: string;
  profile: string;
  installer?: NexusNxmInstaller | null;
  state?: AppState;
}

export interface DetectedGameInfo {
  name: string;
  exe: string;
  installDir: string;
  source: string;
  originLabel: string;
  kind: string;
  engine: string;
  engineLabel: string;
  loaderId: string;
  loaderName: string;
  community: string;
  antiCheat: string;
  moddingStatus: string;
  isModdable: boolean;
  duplicates: string[];
  steamAppId: number | null;
  minecraftVersion: string;
}

export interface ScanCandidatesPayload {
  candidates: DetectedGameInfo[];
  totalFound: number;
  deepScanned: boolean;
  durationSeconds: number;
  dirs: number;
}

export interface ScanProgress {
  phase: string;
  text: string;
  dirs?: number;
  found?: number;
}

export interface InstallProgress {
  active: boolean;
  title?: string;
  mod?: string;
  step?: string;
  percent?: number;
}

export interface LaunchResult {
  launched: boolean;
  blocking?: boolean;
  problems?: string[];
  command?: string;
  error?: string;
}

export interface McProgress {
  active: boolean;
  title?: string;
  step?: string;
}

export interface GameFields {
  key?: string | null;
  name: string;
  kind: "thunderstore" | "minecraft";
  loaderId: string;
  exe: string;
  community: string;
  minecraftLoader: string;
  minecraftVersion: string;
  minecraftLaunchVersion: string;
  minecraftUsername: string;
  minecraftMemoryMb: number;
  minecraftJavaPath: string;
  minecraftJvmArgs: string;
  modrinthProjectType: string;
  nexusGameDomain: string;
  curseForgeGameId: number | null;
  curseForgeClassId: number | null;
  steamAppId: number | null;
  steamMode: number;
  launchModdedArgs: string;
  launchVanillaArgs: string;
  profileRoot: string;
  origin: string;
  engine: string;
  antiCheat: string;
}

export interface CommunityOption {
  identifier: string;
  name: string;
}

export interface InstallResult {
  installed: string[];
  errors: string[];
  state: AppState;
}

export interface McVersionDto {
  id: string;
  mcVersion: string;
  loader: string;
  isModded: boolean;
  javaMajor: number;
  javaComponent: string;
  javaAvailable: boolean;
}

export interface JavaRuntimeInfo {
  major: number;
  version: string;
  path: string;
  source: string;
  component: string;
  managed: boolean;
}

export interface MinecraftVersionsDto {
  mcDir: string;
  mcDirExists: boolean;
  versions: McVersionDto[];
  javas: number[];
  javaList: JavaRuntimeInfo[];
  systemRamMb: number;
  defaultUsername: string;
  defaultLaunchVersion: string;
}

export interface JavaMajorInfo {
  major: number;
  component: string;
  required: boolean;
  versions: string[];
  available: boolean;
  managed: boolean;
  runtime: JavaRuntimeInfo | null;
}

export interface JavaListDto {
  mcDir: string;
  mcVersions: number;
  systemRamMb: number;
  majors: JavaMajorInfo[];
  runtimes: JavaRuntimeInfo[];
  message: string;
}

export interface JavaProgress {
  active: boolean;
  major: number;
  component: string;
  step: string;
  percent: number;
  done: boolean;
  error?: string | null;
}

export interface GameCatalogItem {
  identifier: string;
  name: string;
  configuredKey: string | null;
}

export interface GameCatalogDto {
  items: GameCatalogItem[];
}

export interface LibraryEntry {
  key: string;
  name: string;
  launcher: string;
  launcherLabel: string;
  installDir: string;
  isConfigured: boolean;
  isMinecraft: boolean;
  isModdable: boolean;
  mods: number;
  activeProfile: string;
  artworkDataUrl: string;
  favorite: boolean;
  steamAppId: number | null;
  canLaunch: boolean;
  launchMethod: string;
  launchReason: string;
  canInstall: boolean;
  installReason: string;
  canOpenFolder: boolean;
  openFolderReason: string;
  canOpenInLauncher: boolean;
  openInLauncherReason: string;
  status: string;
  statusReason: string;
}

export interface LibraryLauncher {
  id: string;
  label: string;
  detected: boolean;
  supported: boolean;
  protocol: boolean;
  note: string;
}

export interface LibraryPayload {
  entries: LibraryEntry[];
  launchers: LibraryLauncher[];
  total: number;
}

export interface LibraryActionResult {
  ok: boolean;
  status: "launched" | "opened" | "error" | "unsupported" | string;
  message: string;
  command: string;
}

export type PageId = "discover" | "promotions" | "library" | "games" | "installed" | "profiles" | "local" | "java" | "guides" | "settings" | "web";
