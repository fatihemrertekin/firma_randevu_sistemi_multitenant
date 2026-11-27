// Fresh synthetic localhost5194 → API8101 only; never copy main or production data.
const assert = require('node:assert/strict'), crypto = require('node:crypto')
module.exports = async browser => {
  const state = await require('./appointments-v2-fixture.cjs')(browser, 'http://127.0.0.1:6194')
  const { owner, post, get, fixture } = state
  const profile = await get(owner, '/api/business-profile/')
  assert.equal((await post(owner, '/api/business-profile/', { ...profile, name: 'Atölye Bakım Salonu' })).status(), 200)
  const services = [fixture.service]
  for (const name of ['Saç ve sakal', 'Sakal tasarımı', 'Saç bakımı', 'Saç boyama', 'Fön', 'Kaş tasarımı', 'Cilt bakımı', 'Manikür', 'Pedikür', 'Keratin bakımı', 'Özel bakım', 'Klasik sakal tıraşı']) {
    const r = await post(owner, '/api/services/', { id: crypto.randomUUID(), name, durationMinutes: 30, price: '550.00' })
    assert.equal(r.status(), 201); services.push(await r.json())
  }
  for (const name of ['Aslı Demir', 'Can Aydın', 'Deniz Aksoy', 'Ece Şahin', 'Elif Arslan', 'Mert Çelik', 'Nazlı Yıldız', 'Selin Koç', 'Umut Kurt', 'Zeynep Öztürk']) {
    const r = await post(owner, '/api/staff-members/', { id: crypto.randomUUID(), name })
    assert.equal(r.status(), 201); fixture.members.push(await r.json())
  }
  const passive = fixture.members.find(m => m.name === 'Umut Kurt')
  assert.equal((await post(owner, '/api/staff-members/' + passive.id + '/status', { version: passive.version, isActive: false })).status(), 200)
  const member = await get(owner, '/api/staff-members/' + fixture.members[0].id)
  assert.equal((await post(owner, '/api/staff-members/' + member.id + '/services', { version: member.version, services: [0, 1, 12].map(i => ({ id: services[i].id, version: services[i].version })) })).status(), 200)
  const last = services[12]
  const inactive = await post(owner, '/api/services/' + last.id + '/status', { version: last.version, isActive: false })
  assert.equal(inactive.status(), 200); services[12] = await inactive.json()
  const hours = await get(owner, '/api/staff-members/' + member.id + '/hours')
  assert.equal((await post(owner, '/api/staff-members/' + member.id + '/hours', { version: hours.version, days: hours.days.map(d => d.day === 6 ? { day: 6, isClosed: true, opensAt: null, closesAt: null } : d) })).status(), 200)
  return { ...state, fixture: { ...fixture, services, members: (await get(owner, '/api/staff-members/?pageSize=50')).items, memberId: member.id } }
}
