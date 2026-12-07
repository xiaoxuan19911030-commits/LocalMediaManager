export interface ScraperComposeTemplateOptions {
  amanePort?: number
  metaTubePort?: number
  javinizerPort?: number
  proxyUrl?: string
  dataDir?: string
}

function normalizePort(value: number | undefined, fallback: number): number {
  if (typeof value !== 'number' || !Number.isInteger(value) || value < 1 || value > 65535) {
    return fallback
  }
  return value
}

function normalizeProxy(value: string | undefined): string {
  const trimmed = (value ?? '').trim()
  if (!trimmed) return ''
  try {
    const parsed = new URL(trimmed)
    return parsed.protocol === 'http:' || parsed.protocol === 'https:' ? trimmed : ''
  } catch {
    return ''
  }
}

export function buildScraperComposeYaml(options: ScraperComposeTemplateOptions = {}): string {
  const amanePort = normalizePort(options.amanePort, 18086)
  const metaTubePort = normalizePort(options.metaTubePort, 8080)
  const javinizerPort = normalizePort(options.javinizerPort, 8765)
  const proxy = normalizeProxy(options.proxyUrl)
  const dataDir = (options.dataDir ?? './scraper-data').trim().replace(/[\\/]+$/, '') || './scraper-data'

  const proxyLines = proxy
    ? [
        `      HTTP_PROXY: "${proxy}"`,
        `      HTTPS_PROXY: "${proxy}"`,
        `      ALL_PROXY: "${proxy}"`,
        `      http_proxy: "${proxy}"`,
        `      https_proxy: "${proxy}"`,
        `      NO_PROXY: "localhost,127.0.0.1,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16,host.docker.internal"`,
        `      no_proxy: "localhost,127.0.0.1,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16,host.docker.internal"`,
      ]
    : []

  return [
    'name: lmm-scraper',
    '',
    'services:',
    '  amane:',
    '    image: ghcr.io/sqzw-x/amane:latest',
    '    container_name: lmm-amane',
    '    restart: unless-stopped',
    '    ports:',
    `      - "${amanePort}:8000"`,
    '    environment:',
    '      AMANE_DATA_DIR: /data',
    '      AMANE_LOG_DIR: /data/logs',
    ...proxyLines,
    '    volumes:',
    `      - ${dataDir}/amane-data:/data`,
    '',
    '  metatube:',
    '    image: ghcr.io/metatube-community/metatube-server:latest',
    '    container_name: lmm-metatube',
    '    restart: unless-stopped',
    '    command: ["-dsn", "/config/metatube.db", "-db-auto-migrate"]',
    '    ports:',
    `      - "${metaTubePort}:8080"`,
    '    environment:',
    '      PORT: "8080"',
    ...proxyLines,
    '    volumes:',
    `      - ${dataDir}/metatube-data:/config`,
    '',
    '  javinizer:',
    '    image: ghcr.io/javinizer/javinizer-go:latest',
    '    container_name: lmm-javinizer',
    '    restart: unless-stopped',
    '    ports:',
    `      - "${javinizerPort}:8765"`,
    '    environment:',
    '      JAVINIZER_HOME: /javinizer',
    '      JAVINIZER_CONFIG: /javinizer/config.yaml',
    '      JAVINIZER_DB: /javinizer/javinizer.db',
    '      JAVINIZER_LOG_DIR: /javinizer/logs',
    '      JAVINIZER_TEMP_DIR: /javinizer/temp',
    '      JAVINIZER_SETUP_TRUSTED_CIDRS: "127.0.0.0/8,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16"',
    ...proxyLines,
    '    volumes:',
    `      - ${dataDir}/javinizer-data:/javinizer`,
    '',
  ].join('\n')
}
