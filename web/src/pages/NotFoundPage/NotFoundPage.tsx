import {Button, Card} from '@heroui/react'
import {Link} from 'react-router-dom'

export function NotFoundPage() {
    return (
        <div style={{padding: 24}}>
            <Card>
                <Card.Header>
                    <Card.Title>页面不存在</Card.Title>
                    <Card.Description>该页面不存在。</Card.Description>
                </Card.Header>
                <Card.Footer>
                    <Button asChild>
                        <Link to="/sandbox">进入沙盘</Link>
                    </Button>
                </Card.Footer>
            </Card>
        </div>
    )
}
