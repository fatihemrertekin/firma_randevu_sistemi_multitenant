import { changePermission, permissionGroups, type StaffPermission } from './staffPermissions'
import styles from './StaffAccounts.module.css'

export default function StaffPermissionFields({ value, onChange, disabled }: {
  value: StaffPermission[]; onChange: (value: StaffPermission[]) => void; disabled: boolean
}) {
  return <fieldset className={styles.permissions} disabled={disabled}>
    <legend>Çalışan izinleri</legend>
    <p>Çalışanlar kendilerine verilen izinleri iki aşamalı girişten sonra kullanabilir. Randevunun zamanını değiştirme ve başka personele atama ayrı izinlerdir.</p>
    <p>Randevu işlemleri ve tam telefon erişimi için ajanda izni de gerekir. Tam telefon iznini yalnız iş için gerekiyorsa verin.</p>
    {permissionGroups.map(group => <fieldset key={group.title} className={styles.permissionGroup}>
      <legend>{group.title}</legend>
      {group.permissions.map(([key, label]) => <label className={styles.recipientConfirmation} key={key}>
        <input type="checkbox" checked={value.includes(key)} onChange={event => onChange(changePermission(value, key, event.target.checked))} />
        <span>{label}</span>
      </label>)}
    </fieldset>)}
  </fieldset>
}
