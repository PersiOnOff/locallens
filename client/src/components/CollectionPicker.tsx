import type { CollectionInfo } from '../api'
import { Icon } from './Icon'

export function CollectionPicker({
  collections,
  value,
  disabled,
  onSelect,
  onCreate,
  onRename,
  onDelete,
}: {
  collections: CollectionInfo[]
  value: string | null
  disabled: boolean
  onSelect: (id: string | null) => void
  onCreate: () => void
  onRename: (collection: CollectionInfo) => void
  onDelete: (collection: CollectionInfo) => void
}) {
  const active = collections.find((collection) => collection.id === value)
  return (
    <section className="collection-section" aria-label="Document collections">
      <div className="library-heading">
        <span className="nav-label">COLLECTION</span>
        <button
          className="icon-button"
          aria-label="Create collection"
          title="Create collection"
          disabled={disabled}
          onClick={onCreate}
        >
          <Icon name="plus" size={15} />
        </button>
      </div>
      <div className="collection-controls">
        <Icon name="folder" size={15} />
        <select
          aria-label="Active collection"
          disabled={disabled}
          value={value ?? ''}
          onChange={(event) => onSelect(event.target.value || null)}
        >
          <option value="">All documents</option>
          {collections.map((collection) => (
            <option key={collection.id} value={collection.id}>
              {collection.name} ({collection.documentCount})
            </option>
          ))}
        </select>
        {active && (
          <>
            <button
              className="icon-button"
              aria-label={`Rename collection ${active.name}`}
              disabled={disabled}
              onClick={() => onRename(active)}
            >
              <Icon name="edit" size={13} />
            </button>
            <button
              className="icon-button danger"
              aria-label={`Remove collection ${active.name}`}
              disabled={disabled}
              onClick={() => onDelete(active)}
            >
              <Icon name="trash" size={13} />
            </button>
          </>
        )}
      </div>
    </section>
  )
}
