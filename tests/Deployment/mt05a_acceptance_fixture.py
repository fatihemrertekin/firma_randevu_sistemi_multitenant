"""Run MT08B transitions only against the disposable MT05A fixture."""

import json
import re
import sys
from pathlib import Path
from uuid import UUID

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'deploy'))
import mt08b_migration as migration
import mt08a_backup as backup

action, container, run, tenant_value, operation_value = sys.argv[1:]
if not re.fullmatch('[0-9a-f]{64}', container) or not re.fullmatch('[0-9a-f]{32}', run):
    sys.exit('Unrecognized disposable target.')
identity = backup.docker('inspect', '--format',
    '{{.Name}}|{{index .Config.Labels "tr.firmarandevu.mt05a-run"}}|{{.HostConfig.AutoRemove}}',
    container, stage='Fixture ID').decode().strip()
if identity != f'/fr-mt05a-db-{run}|{run}|true':
    sys.exit('Disposable target not owned by run.')
tenant, operation = UUID(tenant_value), UUID(operation_value)
try:
    if action == 'state':
        print(json.dumps(migration.control_state(container, tenant, operation)))
    elif action == 'maintenance':
        state = json.load(sys.stdin)
        migration.transition(container, state, operation, 'Maintenance', state['schema'], 'Maintenance')
    elif action == 'drain':
        state = migration.control_state(container, tenant, operation)
        migration.wait_drained(container, tenant, state['db'])
    elif action in ('schema', 'activate', 'final'):
        state = migration.control_state(container, tenant, operation)
        status, event = {'schema': ('Maintenance','SchemaVerified'), 'activate': ('Active','Activated'),
                         'final': ('Active','Finalized')}[action]
        migration.transition(container, state, operation, status, state['schema'], event)
    else:
        sys.exit('Unknown fixture action.')
except (RuntimeError, ValueError, OSError, KeyError):
    sys.exit(f'Disposable {action} proof failed.')
