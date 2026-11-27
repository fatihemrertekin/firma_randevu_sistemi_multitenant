const { execFileSync } = require('node:child_process')

module.exports = function mtDocker(args, options) {
  if (process.env.DOCKER_HOST || process.env.DOCKER_CONTEXT || process.env.DOCKER_CONFIG ||
      Object.keys(process.env).some(key => key.startsWith('COMPOSE_'))) {
    throw new Error('Docker/Compose overrides are forbidden in MT E2E.')
  }
  const endpoint = execFileSync('docker', ['context', 'inspect', 'desktop-linux', '--format', '{{.Endpoints.docker.Host}}'],
    { encoding: 'utf8' }).trim()
  if (endpoint !== 'npipe:////./pipe/dockerDesktopLinuxEngine') throw new Error('Local Docker Desktop required.')
  return execFileSync('docker', ['--context', 'desktop-linux', ...args], options)
}
