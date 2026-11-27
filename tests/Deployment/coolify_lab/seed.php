<?php
// Runs only in the disposable Coolify container. The caller captures both streams privately.
use App\Models\{Application, ApplicationDeploymentQueue, InstanceSettings, PersonalAccessToken, PrivateKey, Project, Server, Service, StandalonePostgresql, Team, User};
use Illuminate\Support\Facades\{DB, Hash};

function token(User $user, Team $team, string $name, array $abilities, ?string $project = null): string {
    $grant = $project === null ? ['scope' => 'team', 'uuid' => null, 'levels' => $abilities]
        : ['scope' => 'project', 'uuid' => $project, 'levels' => ['read']];
    $fresh = $user->createToken($name, $abilities, now()->addHour(), $team->id);
    $fresh->accessToken->forceFill(['scopes' => [$grant]])->save();
    return $fresh->plainTextToken;
}

function createFixtures(array $input, Closure $step): array {
    $step('user');
    $user = User::forceCreate(['name' => 'P2B synthetic user', 'email' => 'coolify-lab@example.test',
        'password' => Hash::make($input['user_password']), 'email_verified_at' => now()]);
    $step('teams');
    $team = Team::forceCreate(['name' => 'P2B A', 'personal_team' => false]);
    $other = Team::forceCreate(['name' => 'P2B B', 'personal_team' => false]);
    $step('memberships');
    $user->teams()->attach($team->id, ['role' => 'owner']);
    $user->teams()->attach($other->id, ['role' => 'owner']);
    $step('ssh-keys');
    $key = PrivateKey::forceCreate(['name' => 'P2B disposable SSH', 'team_id' => $team->id, 'private_key' => $input['ssh_key']]);
    $foreignKey = PrivateKey::forceCreate(['name' => 'P2B foreign SSH', 'team_id' => $other->id,
        'private_key' => $input['foreign_ssh_key']]);
    $step('server-primary');
    $server = Server::forceCreate(['name' => 'P2B same name', 'ip' => $input['ssh_host'], 'port' => 18422,
        'user' => 'root', 'team_id' => $team->id, 'private_key_id' => $key->id, 'proxy' => ['type' => 'NONE']]);
    $step('server-settings');
    $server->settings->forceFill(['is_reachable' => true, 'is_usable' => true, 'ssh_host_key' => $input['host_key'],
        'is_ssh_host_key_check_enforced' => true, 'ssh_host_key_source' => 'manual', 'ssh_host_key_trusted_at' => now(),
        'is_sentinel_enabled' => false, 'is_metrics_enabled' => false])->save();
    $step('server-empty');
    $empty = Server::forceCreate(['name' => $server->name, 'ip' => $input['ssh_host'], 'port' => 18423,
        'team_id' => $team->id, 'private_key_id' => $key->id, 'proxy' => ['type' => 'NONE']]);
    $step('server-foreign');
    $foreign = Server::forceCreate(['name' => 'P2B other team', 'ip' => $input['ssh_host'], 'port' => 18424,
        'team_id' => $other->id, 'private_key_id' => $foreignKey->id, 'proxy' => ['type' => 'NONE']]);
    $step('observer-settings');
    foreach ([$empty, $foreign] as $observer) {
        $observer->settings->forceFill(['is_sentinel_enabled' => false, 'is_metrics_enabled' => false])->save();
    }
    $step('project');
    $project = Project::forceCreate(['name' => 'P2B fixtures', 'team_id' => $team->id]);
    $step('environment');
    $env = $project->environments()->where('name', 'production')->sole();
    $step('destination');
    $destination = $server->standaloneDockers()->sole();
    $target = ['environment_id' => $env->id, 'destination_id' => $destination->id, 'destination_type' => $destination->getMorphClass()];
    $step('application');
    $sampleApp = Application::forceCreate($target + ['name' => 'Inventory application', 'git_repository' => 'example.invalid/p2b',
        'git_branch' => 'main', 'build_pack' => 'dockerimage', 'ports_exposes' => '8080']);
    $step('postgresql');
    $sampleDb = StandalonePostgresql::forceCreate($target + ['name' => 'Inventory PostgreSQL', 'postgres_user' => 'fixture',
        'postgres_password' => $input['canary'], 'postgres_db' => 'fixture']);
    $step('token-read');
    $read = token($user, $team, 'p2b-read', ['read']);
    $step('token-revocable');
    $revoked = token($user, $team, 'p2b-revocable', ['read']);
    $step('token-scoped');
    $scoped = token($user, $team, 'p2b-scoped', ['read'], $project->uuid);
    $step('token-setup');
    $setup = token($user, $team, 'p2b-setup', ['read', 'write', 'deploy', 'delete']);

    return ['read' => $read, 'revoked' => $revoked, 'scoped' => $scoped, 'setup' => $setup,
        'server' => $server->uuid, 'empty' => $empty->uuid, 'foreign' => $foreign->uuid,
        'project' => $project->uuid, 'environment' => $env->uuid, 'application' => $sampleApp->uuid, 'database' => $sampleDb->uuid];
}

$operation = 'bootstrap';
$completed = 'none';
$step = static function (string $next) use (&$operation, &$completed): void {
    $completed = $operation;
    $operation = $next;
};
$bufferLevel = ob_get_level();
ob_start();
try {
    require '/var/www/html/vendor/autoload.php';
    $app = require '/var/www/html/bootstrap/app.php';
    $app->make(Illuminate\Contracts\Console\Kernel::class)->bootstrap();

    $step('input');
    $input = json_decode(stream_get_contents(STDIN), true, flags: JSON_THROW_ON_ERROR);
    $result = (object) [];
    switch ($input['action'] ?? null) {
        case 'api':
            $step('api-settings');
            InstanceSettings::findOrFail(0)->forceFill(['is_api_enabled' => $input['enabled']])->save();
            break;
        case 'revoke':
            $step('revoke-token');
            PersonalAccessToken::where('name', 'p2b-revocable')->sole()->delete();
            break;
        case 'counts':
            $step('counts');
            $result = ['services' => Service::count(), 'applications' => Application::count(),
                'databases' => StandalonePostgresql::count(), 'deployments' => ApplicationDeploymentQueue::count()];
            break;
        case 'seed':
            $result = DB::transaction(static function () use ($input, $step): array {
                $fixtures = createFixtures($input, $step);
                $step('commit');
                return $fixtures;
            });
            break;
        default:
            throw new InvalidArgumentException();
    }
    $step('encode');
    $json = json_encode($result, JSON_THROW_ON_ERROR);
} catch (Throwable $error) {
    while (ob_get_level() > $bufferLevel) {
        ob_end_clean();
    }
    $class = get_class($error);
    if (str_contains($class, '@')) {
        $class = 'Throwable';
    }
    $state = 'n/a';
    for ($cause = $error; $cause !== null; $cause = $cause->getPrevious()) {
        $code = $cause instanceof PDOException ? ($cause->errorInfo[0] ?? null) : null;
        if (is_string($code) && preg_match('/^[0-9A-Z]{5}$/D', $code)) {
            $state = $code;
            break;
        }
    }
    // Never let Laravel's CLI exception renderer serialize a query or a secret.
    fwrite(STDERR, "P2B_SEED last=$completed step=$operation class=$class sqlstate=$state\n");
    exit(1);
}
while (ob_get_level() > $bufferLevel) {
    ob_end_clean();
}
fwrite(STDOUT, $json."\n");
