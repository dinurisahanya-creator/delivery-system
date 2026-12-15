import { useEffect, useState } from 'react'

async function api(path, method = 'GET', body) {
  const token = JSON.parse(sessionStorage.getItem('user') || 'null')?.token
  const res = await fetch('/api' + path, {
    method,
    headers: { 'Content-Type': 'application/json', ...(token && { Authorization: 'Bearer ' + token }) },
    body: body && JSON.stringify(body)
  })
  const text = await res.text()
  let data = null
  try { data = text ? JSON.parse(text) : null } catch { data = text }
  if (!res.ok) throw new Error(typeof data === 'string' && data ? data : `Request failed (${res.status}). Log in again.`)
  return data
}
const run = fn => fn().catch(e => alert(e.message))

function ThemeToggle() {
  const [theme, setTheme] = useState(() => localStorage.getItem('theme') || 'light')
  useEffect(() => { document.documentElement.dataset.theme = theme; localStorage.setItem('theme', theme) }, [theme])
  return <button className="theme" onClick={() => setTheme(theme === 'dark' ? 'light' : 'dark')}>{theme === 'dark' ? '☀️ Light' : '🌙 Dark'}</button>
}

export default function App() {
  return <><ThemeToggle /><Screens /></>
}

function Screens() {
  const [user, setUser] = useState(() => JSON.parse(sessionStorage.getItem('user') || 'null'))
  const save = u => { u ? sessionStorage.setItem('user', JSON.stringify(u)) : sessionStorage.removeItem('user'); setUser(u) }
  if (!user) return <Auth onLogin={save} />
  return (
    <main>
      <div className="map" aria-hidden="true">
        <svg viewBox="0 0 1600 900" preserveAspectRatio="xMidYMid slice">
          <path d="M80 820 C80 620 340 680 300 460 S60 300 180 120" />
          <path d="M1520 80 C1520 300 1240 260 1300 480 S1560 640 1400 820" />
          {[[80, 820], [180, 120], [1520, 80], [1400, 820]].map(([x, y]) => <g key={x} transform={`translate(${x} ${y})`}><circle r="22" /><circle r="8" className="dot" /></g>)}
        </svg>
      </div>
      <header><h1>🛵 Delivery</h1><span>{user.name}<small>{user.role}</small></span><button className="plain" onClick={() => save(null)}>Log out</button></header>
      {user.role === 'customer' && <Shop />}
      {user.role === 'store' && <Products />}
      {user.role === 'admin' && <Users />}
      <Orders role={user.role} />
    </main>
  )
}

function Scene() {
  return (
    <div className="scene" aria-hidden="true">
      {['🍔', '📦', '🍕', '🛍️', '🥤', '🎁'].map((icon, i) => <span className={`float f${i}`} key={icon}>{icon}</span>)}
      <div className="city">{[90, 150, 110, 190, 130, 80, 170, 120, 200, 100, 140, 90].map((h, i) => <b key={i} style={{ height: h }} />)}</div>
      <div className="highway"><span className="van">🚚</span><span className="bike">🛵</span></div>
    </div>
  )
}

function Auth({ onLogin }) {
  const [isNew, setNew] = useState(false)
  const submit = e => {
    e.preventDefault()
    const f = Object.fromEntries(new FormData(e.target))
    run(async () => onLogin(await api(isNew ? '/auth/register' : '/auth/login', 'POST', f)))
  }
  return (
    <>
    <Scene />
    <main className="auth">
      <p>Food and goods delivered to your door</p>
      <h1>{isNew ? 'Create account' : 'Log in'}</h1>
      <form onSubmit={submit}>
        {isNew && <input name="name" placeholder="Name (or store name)" required />}
        <input name="email" type="email" placeholder="Email" required />
        <input name="password" type="password" placeholder="Password" minLength="6" required />
        {isNew && <select name="role"><option value="customer">Customer</option><option value="store">Store owner</option><option value="rider">Rider</option></select>}
        <button>{isNew ? 'Create account' : 'Log in'}</button>
      </form>
      <button className="link" onClick={() => setNew(!isNew)}>{isNew ? 'I already have an account' : 'Create a new account'}</button>
    </main>
    </>
  )
}

function Shop() {
  const [stores, setStores] = useState([])
  const [storeId, setStoreId] = useState(null)
  const [products, setProducts] = useState([])
  const [cart, setCart] = useState({})
  useEffect(() => { run(async () => setStores(await api('/stores'))) }, [])
  const open = id => run(async () => { setProducts(await api(`/stores/${id}/products`)); setStoreId(id); setCart({}) })
  const add = (id, n) => setCart({ ...cart, [id]: Math.max(0, (cart[id] || 0) + n) })
  const total = products.reduce((s, p) => s + p.price * (cart[p.id] || 0), 0)
  const order = e => {
    e.preventDefault()
    const address = new FormData(e.target).get('address')
    const items = Object.entries(cart).filter(([, q]) => q > 0).map(([id, q]) => ({ productId: +id, quantity: q }))
    run(async () => { await api('/orders', 'POST', { storeId, address, items }); setCart({}); alert('Order placed') })
  }
  return (
    <section>
      <h2>Stores</h2>
      {!stores.length && <p className="empty">No stores yet. A store owner needs to register first.</p>}
      <nav>{stores.map(s => <button key={s.id} className={s.id === storeId ? 'store on' : 'store'} onClick={() => open(s.id)}>🏪 {s.name}</button>)}</nav>
      {storeId && !products.length && <p>This store has no products yet.</p>}
      <div className="grid">
        {products.map(p => (
          <div className="product" key={p.id}>
            {p.image ? <img className="photo" src={p.image} alt={p.name} /> : <div className="photo">No photo</div>}
            <h3>{p.name}</h3>
            <span>Rs. {p.price}</span>
            <div className="qty">
              <button className="plain" aria-label={`Remove one ${p.name}`} onClick={() => add(p.id, -1)}>−</button>
              <b>{cart[p.id] || 0}</b>
              <button aria-label={`Add one ${p.name}`} onClick={() => add(p.id, 1)}>+</button>
            </div>
          </div>
        ))}
      </div>
      {total > 0 && <form className="cart" onSubmit={order}><input name="address" placeholder="Delivery address" required /><button>Order Rs. {total} (cash on delivery)</button></form>}
    </section>
  )
}

// shrink the photo in the browser before saving it
async function shrink(file) {
  const img = await createImageBitmap(file)
  const scale = Math.min(1, 500 / Math.max(img.width, img.height))
  const canvas = document.createElement('canvas')
  canvas.width = img.width * scale
  canvas.height = img.height * scale
  const ctx = canvas.getContext('2d')
  ctx.fillStyle = '#fff'
  ctx.fillRect(0, 0, canvas.width, canvas.height)
  ctx.drawImage(img, 0, 0, canvas.width, canvas.height)
  return canvas.toDataURL('image/jpeg', 0.8)
}

function Products() {
  const [list, setList] = useState([])
  const load = () => run(async () => setList(await api('/my-products')))
  useEffect(() => { load() }, [])
  const save = (e, id) => {
    e.preventDefault()
    const form = e.target
    const f = Object.fromEntries(new FormData(form))
    run(async () => {
      const image = f.photo?.size ? await shrink(f.photo) : null
      await api(id ? `/products/${id}` : '/products', id ? 'PUT' : 'POST', { name: f.name, price: +f.price, image })
      form.photo.value = ''
      if (!id) form.reset()
      load()
    })
  }
  return (
    <section>
      <h2>Products</h2>
      {[...list, {}].map(p => (
        <form key={p.id || 'new'} onSubmit={e => save(e, p.id)}>
          <input name="name" defaultValue={p.name} placeholder="Product name" required />
          <input name="price" type="number" step="0.01" min="0.01" defaultValue={p.price} placeholder="Price" required />
          {p.image && <img className="thumb" src={p.image} alt={p.name} />}
          <input name="photo" type="file" accept="image/*" aria-label="Product photo" />
          <button>{p.id ? 'Save' : 'Add'}</button>
          {p.id && <button type="button" className="plain" onClick={() => run(async () => { await api(`/products/${p.id}`, 'DELETE'); load() })}>Delete</button>}
        </form>
      ))}
    </section>
  )
}

const steps = ['placed', 'accepted', 'ready', 'on_the_way', 'delivered']

const actions = {
  customer: { placed: [['cancelled', 'Cancel']] },
  store: { placed: [['accepted', 'Accept'], ['cancelled', 'Reject']], accepted: [['ready', 'Mark ready']] },
  rider: { ready: [['on_the_way', 'Pick up']], on_the_way: [['delivered', 'Mark delivered']] }
}

function Orders({ role }) {
  const [orders, setOrders] = useState([])
  const load = () => api('/orders').then(setOrders).catch(() => {})
  useEffect(() => { load(); const t = setInterval(load, 5000); return () => clearInterval(t) }, [])
  return (
    <section>
      <h2>Orders</h2>
      {!orders.length && <p className="empty">No orders yet.</p>}
      {orders.map(o => (
        <article key={o.id}>
          <div className="top"><b>Order #{o.id}</b><mark className={o.status}>{o.status.replaceAll('_', ' ')}</mark></div>
          {o.status !== 'cancelled' && (
            <div className="road" aria-hidden="true">
              <span className={o.status === 'delivered' ? 'rider arrived' : 'rider'} style={{ left: `${(steps.indexOf(o.status) + 1) * 20}%` }}><i>🛵</i></span>
            </div>
          )}
          {o.status !== 'cancelled' && (
            <ol className="track">
              {steps.map((st, i) => <li key={st} className={i <= steps.indexOf(o.status) ? 'done' : ''}>{st.replaceAll('_', ' ')}</li>)}
            </ol>
          )}
          <p>{o.items.map(i => `${i.quantity} × ${i.name}`).join(', ')}<br />Rs. {o.total}, {o.address}</p>
          {actions[role]?.[o.status]?.map(([status, label]) => (
            <button key={status} onClick={() => run(async () => { await api(`/orders/${o.id}/status`, 'PUT', { status }); load() })}>{label}</button>
          ))}
        </article>
      ))}
    </section>
  )
}

function Users() {
  const [users, setUsers] = useState([])
  useEffect(() => { run(async () => setUsers(await api('/admin/users'))) }, [])
  return <section><h2>Users</h2>{users.map(u => <div className="row" key={u.id}><span>{u.name}</span><span>{u.email}</span><b>{u.role}</b></div>)}</section>
}