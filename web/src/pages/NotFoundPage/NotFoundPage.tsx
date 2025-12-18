import { Button, Card } from '@heroui/react'
import { Link } from 'react-router-dom'

export function NotFoundPage() {
  return (
    <div style={{ padding: 24 }}>
      <Card>
        <Card.Header>
          <Card.Title>Not Found</Card.Title>
          <Card.Description>Page does not exist.</Card.Description>
        </Card.Header>
        <Card.Footer>
          <Button asChild>
            <Link to="/sandbox">Go to Sandbox</Link>
          </Button>
        </Card.Footer>
      </Card>
    </div>
  )
}

