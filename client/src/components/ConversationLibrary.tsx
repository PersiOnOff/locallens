import type { ConversationInfo } from '../api'
import { Icon } from './Icon'

export function ConversationLibrary({
  conversations,
  activeId,
  query,
  onQuery,
  onOpen,
  onRename,
  onDelete,
  disabled,
}: {
  conversations: ConversationInfo[]
  activeId: string | null
  query: string
  onQuery: (value: string) => void
  onOpen: (id: string) => void
  onRename: (conversation: ConversationInfo) => void
  onDelete: (conversation: ConversationInfo) => void
  disabled: boolean
}) {
  return (
    <section className="history-section" aria-label="Saved conversations">
      <div className="library-heading">
        <span className="nav-label">CONVERSATIONS</span>
        <span className="count-badge">{conversations.length}</span>
      </div>
      <label className="library-search">
        <Icon name="search" size={14} />
        <input
          aria-label="Search conversations"
          placeholder="Find a conversation…"
          value={query}
          onChange={(event) => onQuery(event.target.value)}
        />
      </label>
      <div className="history-list">
        {conversations.map((conversation) => (
          <div
            key={conversation.id}
            className={`history-row ${activeId === conversation.id ? 'chosen' : ''}`}
          >
            <button
              className="history-open"
              title={conversation.title}
              disabled={disabled}
              onClick={() => onOpen(conversation.id)}
            >
              <Icon name="chat" size={14} />
              <span>
                {conversation.title}
                <small>
                  {conversation.messageCount
                    ? `${Math.floor(conversation.messageCount / 2)} questions`
                    : 'New conversation'}
                </small>
              </span>
            </button>
            <div className="history-actions">
              <button
                className="icon-button"
                aria-label={`Rename ${conversation.title}`}
                title="Rename conversation"
                disabled={disabled}
                onClick={() => onRename(conversation)}
              >
                <Icon name="edit" size={13} />
              </button>
              <button
                className="icon-button danger"
                aria-label={`Delete conversation ${conversation.title}`}
                title="Delete conversation"
                disabled={disabled}
                onClick={() => onDelete(conversation)}
              >
                <Icon name="trash" size={13} />
              </button>
            </div>
          </div>
        ))}
        {!conversations.length && (
          <p className="history-empty">
            {query ? 'No matching conversations.' : 'Your conversations will find a home here.'}
          </p>
        )}
      </div>
    </section>
  )
}
